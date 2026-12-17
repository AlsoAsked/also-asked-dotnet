using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using AlsoAsked.Internal.Configuration;
using AlsoAsked.Internal.Errors;
using AlsoAsked.Internal.Http;

namespace AlsoAsked.Internal.Requests;

/// <summary>Sends a request with the contract's retry policy, one attempt at a time.</summary>
internal sealed class RetryLoop
{
    private readonly Attempts attempts;
    private readonly RequestErrors errors;
    private readonly Seams seams;
    private readonly Action<string>? logger;

    internal RetryLoop(
        Attempts attempts,
        RequestErrors errors,
        Seams seams,
        Action<string>? logger = null
    )
    {
        this.attempts = attempts;
        this.errors = errors;
        this.seams = seams;
        this.logger = logger;
    }

    /// <summary>Sends one logical request with the contract's retry policy.</summary>
    internal async Task<Outcome> RequestAsync(RequestSpec spec)
    {
        var exchange = new Exchange(spec);
        while (true)
        {
            if (!(spec.FirstAttemptAtOnce && exchange.AttemptNumber == 0))
            {
                // A bound that passed after a 429's sleep ended the call at that 429, whether or not the sleep was
                // cut; a later attempt that got no response, or only part of one, ends it as a timeout.
                RaiseIfBounded(
                    exchange,
                    exchange.LastSent is { Kind: SentKind.Whole, Reply: { Status: 429 } last }
                        ? last
                        : null
                );
            }

            spec.CancellationToken.ThrowIfCancellationRequested();
            exchange.AttemptNumber++;
            var sent = await attempts.SendAsync(exchange).ConfigureAwait(false);
            Diagnostics.Response(
                logger,
                spec,
                exchange.AttemptNumber,
                sent,
                Math.Max(0, (seams.Time.GetUtcNow() - sent.SentAt).TotalMilliseconds)
            );
            exchange.LastSent = sent;
            exchange.LastAttemptAt = sent.SentAt;
            if (sent.Kind != SentKind.None && sent.Reply is { } reply)
            {
                exchange.Record(reply);
                exchange.LastResponseAt = reply.ArrivedAt;
            }

            exchange.SearchState?.Remember(exchange.Identity());
            if (
                sent.Kind == SentKind.None
                || (sent.Kind == SentKind.Partial && sent.Reply!.Status < 300)
            )
            {
                await RetryConnectionAsync(exchange, sent).ConfigureAwait(false);
                continue;
            }

            var outcome = await HandleResponseAsync(exchange, sent).ConfigureAwait(false);
            if (outcome is not null)
            {
                return outcome;
            }
        }
    }

    private async Task<Outcome?> HandleResponseAsync(Exchange exchange, Sent sent)
    {
        var reply = sent.Reply!;
        var whole = sent.Kind == SentKind.Whole;
        exchange.RateLimitRun = reply.Status == 429 ? exchange.RateLimitRun + 1 : 0;
        if (whole && DeletedAfterUncertainFailure(exchange, reply))
        {
            return Done(exchange, reply);
        }

        var action = Classify(exchange, reply);
        if (action.Kind == ActionKind.Done && whole)
        {
            return Done(exchange, reply);
        }

        if (action.Kind == ActionKind.Retry)
        {
            await RetryAsync(exchange, action, reply).ConfigureAwait(false);
            return null;
        }

        throw errors.ErrorFor(reply, exchange);
    }

    private static Outcome Done(Exchange exchange, Reply reply) =>
        new(reply, RequestErrors.MetaOf(reply, exchange.Spec.MetaIdempotencyKey), exchange);

    private PolicyAction Classify(Exchange exchange, Reply reply) =>
        Policy.Classify(
            new Classification(
                reply.Status,
                reply.Status >= 300 ? reply.Typed.Type : null,
                exchange.IsPost,
                exchange.IsPoll,
                errors.RetryAfter(reply),
                exchange.RetryNumber + 1,
                exchange.RateLimitRun,
                exchange.ConflictAttempt + 1,
                exchange.Spec.MaxRetryWait
            )
        );

    private async Task RetryAsync(Exchange exchange, PolicyAction action, Reply reply)
    {
        var spec = exchange.Spec;
        var search = spec.Search;
        if (!action.RateLimited)
        {
            exchange.SawUncertainFailure = true;
        }

        if (action.Ambiguous)
        {
            exchange.MarkAmbiguous();
        }

        if (action.Conflict)
        {
            exchange.ConflictAttempt++;
        }
        else if (!((exchange.IsPoll && action.RateLimited) || exchange.UseRetry()))
        {
            throw errors.ErrorFor(reply, exchange);
        }

        // Only a 409's sleep is cut at the conflict budget; 429 and backoff sleeps answer to the wait timeout.
        var bounds = new List<Bound?> { spec.WaitBound };
        if (action.Conflict)
        {
            bounds.Add(search?.ConflictBound);
        }

        // An attempt that a cancel or a bound that already passed ends draws no jitter and doesn't sleep; a sleep that
        // starts draws even when a bound or a cancel then cuts it (CONTRACT.md, "Jitter").
        spec.CancellationToken.ThrowIfCancellationRequested();
        if (EndedBeforeSleep(bounds))
        {
            throw errors.Deadline(exchange, reply);
        }

        var (sleep, cut) = Policy.BoundedDelay(action.DelayFor!(seams.Random()), bounds);
        Diagnostics.Retry(logger, spec, exchange.AttemptNumber, sleep, $"status {reply.Status}");
        await TimeProviderDelay
            .DelayAsync(seams.Time, sleep, spec.CancellationToken)
            .ConfigureAwait(false);
        var pastBound =
            action.Conflict
            && (search?.ConflictBound?.Expired() == true || spec.WaitBound?.Expired() == true);
        if (!cut && !pastBound)
        {
            return;
        }

        throw errors.Deadline(exchange, reply);
    }

    private static bool EndedBeforeSleep(IReadOnlyList<Bound?> bounds)
    {
        foreach (var bound in bounds)
        {
            if (bound?.Expired() == true)
            {
                return true;
            }
        }

        return false;
    }

    private async Task RetryConnectionAsync(Exchange exchange, Sent sent)
    {
        var spec = exchange.Spec;
        exchange.MarkAmbiguous();
        exchange.SawUncertainFailure = true;
        var partial = sent.Kind == SentKind.Partial ? sent.Reply : null;
        RaiseIfBounded(exchange, partial);
        if (!exchange.UseRetry())
        {
            throw errors.Connection(exchange, sent);
        }

        var (sleep, cut) = Policy.BoundedDelay(
            Policy.Backoff(exchange.RetryNumber, seams.Random()),
            [spec.WaitBound]
        );
        Diagnostics.Retry(
            logger,
            spec,
            exchange.AttemptNumber,
            sleep,
            sent.TimedOut ? "timeout" : "no response"
        );
        await TimeProviderDelay
            .DelayAsync(seams.Time, sleep, spec.CancellationToken)
            .ConfigureAwait(false);
        if (cut)
        {
            throw errors.Deadline(exchange, partial);
        }
    }

    // A DELETE's typed not_found on a retry after any earlier no-response or 5xx counts as success: the earlier
    // attempt may have deleted the search. A 429 between them doesn't clear that. No confirming GET is sent.
    private static bool DeletedAfterUncertainFailure(Exchange exchange, Reply reply)
    {
        var spec = exchange.Spec;
        return spec.Method == "DELETE"
            && reply.Status == 404
            && reply.Typed.Type == "not_found"
            && exchange.AttemptNumber > 1
            && exchange.SawUncertainFailure;
    }

    private void RaiseIfBounded(Exchange exchange, Reply? reply)
    {
        if (exchange.Spec.WaitBound?.Expired() == true)
        {
            throw errors.Deadline(exchange, reply);
        }
    }
}
