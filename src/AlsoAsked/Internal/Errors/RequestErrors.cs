using System;
using System.Collections.Generic;
using System.Globalization;
using AlsoAsked.Internal.Configuration;
using AlsoAsked.Internal.Http;
using AlsoAsked.Internal.Requests;

namespace AlsoAsked.Internal.Errors;

/// <summary>
/// Builds every error a request can end with, from the exchange and the response it ended on: the contract's typed
/// and untyped API errors, the unusable-response and redirect errors, the timeouts and connection failures, and the
/// outcome-unknown wrapper of a search POST.
/// </summary>
internal sealed class RequestErrors
{
    private static readonly HashSet<string> ProvesNoSearch =
    [
        "invalid_body",
        "insufficient_credits",
        "validation",
        "idempotency_key_mismatch",
    ];

    private readonly Func<DateTimeOffset> now;

    internal RequestErrors(Func<DateTimeOffset> now) => this.now = now;

    /// <summary>Returns the response's metadata, with the search's key and whether the server replayed it.</summary>
    internal static ResponseMeta MetaOf(Reply reply, string? key) =>
        ReplyReader.BuildMeta(
            reply,
            key,
            string.Equals(reply.Header("Idempotent-Replayed"), "true", StringComparison.Ordinal)
        );

    /// <summary>Returns the parsed Retry-After, in milliseconds.</summary>
    internal double? RetryAfter(Reply reply) => ReplyReader.ParseRetryAfter(reply, now());

    /// <summary>Builds the contract's error for a response that isn't a success.</summary>
    internal Exception ErrorFor(Reply reply, Exchange exchange)
    {
        var spec = exchange.Spec;
        var identity = exchange.Identity();
        var pending = exchange.AmbiguousPost;
        if (reply.IsRedirect)
        {
            var redirect = Unexpected(
                reply,
                exchange,
                new UnexpectedDetail { Identity = identity }
            );
            return pending is null
                ? redirect
                : OutcomeUnknown(exchange, pending, reply, redirect, identity);
        }

        var body = reply.Typed;
        var bodyType = body.Type;
        var retryAfter = RetryAfter(reply);
        var (meta, who) = WithBodyRayId(MetaOf(reply, spec.IdempotencyKey), identity, body);
        identity = who;
        var retryable = IsRetryable(reply, bodyType);

        var typedMessage = bodyType is null ? null : body.Message;
        var message =
            (typedMessage ?? UntypedMessage(reply, body, retryAfter))
            + TrailingHint(bodyType, typedMessage, body, reply, retryAfter)
            + Messages.RequestSuffix(identity, now());
        exchange.SearchState?.RememberResponse(meta, identity);
        var error = Create(bodyType, reply, body, message);
        error.StatusCode = reply.Status;
        error.ErrorType = bodyType;
        error.RequestIds = identity.RequestIds;
        error.RayIds = identity.RayIds;
        error.Attempts = exchange.AttemptNumber;
        error.IdempotencyKey = spec.IdempotencyKey;
        error.ContentType = bodyType is null ? reply.Header("Content-Type") : null;
        error.BodyExcerpt = bodyType is null ? Messages.BodyExcerpt(reply.Body) : null;
        error.Retryable = retryable;
        Fill(error, meta, retryAfter, exchange.SearchId);
        if (pending is not null && !(bodyType is not null && ProvesNoSearch.Contains(bodyType)))
        {
            return OutcomeUnknown(exchange, pending, reply, error, identity);
        }

        return error;
    }

    /// <summary>Builds the error for a response the SDK can't use: a 3xx, or a body that doesn't decode.</summary>
    internal UnexpectedResponseException Unexpected(
        Reply reply,
        Exchange exchange,
        UnexpectedDetail detail
    )
    {
        var spec = exchange.Spec;
        var identity = detail.Identity ?? exchange.Identity();
        var message = reply.IsRedirect
            ? Messages.Redirect(reply.Header("Location"), identity, now())
            : Messages.DecodeFailure(reply.Status, identity, detail.ResendKey, now());
        var error = new UnexpectedResponseException(message, detail.Cause)
        {
            StatusCode = reply.Status,
            RequestIds = identity.RequestIds,
            RayIds = identity.RayIds,
            Attempts = exchange.AttemptNumber,
            IdempotencyKey = spec.IdempotencyKey,
            ContentType = reply.Header("Content-Type"),
            BodyExcerpt = Messages.BodyExcerpt(reply.Body),
            Location = reply.Header("Location"),
        };
        Fill(error, MetaOf(reply, spec.IdempotencyKey), RetryAfter(reply), exchange.SearchId);
        return error;
    }

    /// <summary>
    /// Builds the error of a call whose time limit passed: a wait-timeout error once the search is known, an
    /// outcome-unknown error for an ambiguous POST, the 429's own error for a rate-limited call, and a timeout
    /// otherwise.
    /// </summary>
    internal Exception Deadline(Exchange exchange, Reply? reply)
    {
        var spec = exchange.Spec;
        var state = exchange.SearchState;
        var knownId = exchange.SearchId;
        if (knownId is not null)
        {
            var meta = reply is null ? null : MetaOf(reply, spec.IdempotencyKey);
            return WaitTimeoutError(
                knownId,
                spec.IdempotencyKey,
                state?.LastSearch,
                exchange.AttemptNumber > 0 ? exchange.Identity() : state?.LastIdentity,
                // Before this request's first attempt the last response is the previous request's; after one, a
                // request that got no response carries none.
                exchange.AttemptNumber > 0
                    ? meta
                    : state?.LastMeta,
                reply is null ? null : RetryAfter(reply)
            );
        }

        var pending = exchange.AmbiguousPost;
        if (pending is not null)
        {
            return OutcomeUnknown(exchange, pending, reply, null);
        }

        if (reply is { Status: 429 })
        {
            return ErrorFor(reply, exchange);
        }

        var timeout = new ApiTimeoutException(Messages.Deadline(exchange.Identity(), now()))
        {
            RequestIds = [.. exchange.RequestIds],
            RayIds = [.. exchange.RayIds],
            Attempts = exchange.AttemptNumber,
            IdempotencyKey = spec.IdempotencyKey,
            Retryable = true,
        };
        return timeout;
    }

    /// <summary>Builds the error of an attempt that got no whole response, once the retries are used up.</summary>
    internal Exception Connection(Exchange exchange, Sent sent)
    {
        var spec = exchange.Spec;
        var reply = sent.Kind == SentKind.Partial ? sent.Reply : null;
        var meta = reply is null ? null : MetaOf(reply, spec.IdempotencyKey);
        var message = Messages.Connection(sent.TimedOut, exchange.Identity(), now());
        ApiConnectionException failure = sent.TimedOut
            ? new ApiTimeoutException(message, sent.Error)
            : new ApiConnectionException(message, sent.Error);
        failure.RequestIds = [.. exchange.RequestIds];
        failure.RayIds = [.. exchange.RayIds];
        failure.Attempts = exchange.AttemptNumber;
        failure.IdempotencyKey = spec.IdempotencyKey;
        failure.Retryable = true;
        Fill(failure, meta, null, exchange.SearchId);
        var pending = exchange.AmbiguousPost;
        return pending is null ? failure : OutcomeUnknown(exchange, pending, reply, failure);
    }

    /// <summary>Wraps the last error of an ambiguous POST /search in the outcome-unknown error.</summary>
    internal SearchOutcomeUnknownException OutcomeUnknown(
        Exchange exchange,
        PendingPost pending,
        Reply? reply,
        Exception? cause,
        RequestIdentity? identity = null
    )
    {
        var who = identity ?? exchange.Identity();
        var state = pending.State;
        var message = Messages.OutcomeUnknown(
            pending.Key,
            state.FirstSentAt,
            state.ConflictBudgetExhausted,
            exchange.AttemptNumber,
            who,
            now()
        );
        var error = new SearchOutcomeUnknownException(message, cause)
        {
            IdempotencyKey = pending.Key,
            SearchInputs = state.SearchInputs,
            FirstSentAt = state.FirstSentAt,
            RetryBefore = state.FirstSentAt.AddMilliseconds(Defaults.IdempotencyKeyRetention),
            Attempts = exchange.AttemptNumber,
            RequestIds = who.RequestIds,
            RayIds = who.RayIds,
        };
        Fill(
            error,
            reply is null ? null : MetaOf(reply, pending.Key),
            reply is null ? null : RetryAfter(reply),
            state.SearchId
        );
        return error;
    }

    /// <summary>Builds the error for a wait that outlived its bound.</summary>
    internal SearchWaitTimeoutException WaitTimeoutError(
        string searchId,
        string? key,
        Search? lastSearch,
        RequestIdentity? identity,
        ResponseMeta? meta,
        double? retryAfter
    )
    {
        var error = new SearchWaitTimeoutException(Messages.WaitTimeout(searchId, identity, now()))
        {
            LastSearch = lastSearch,
            IdempotencyKey = key,
        };
        Fill(error, meta, retryAfter, searchId);
        return error;
    }

    /// <summary>Builds the error for a search that is deleted.</summary>
    internal SearchDeletedException DeletedError(
        string searchId,
        string? key,
        RequestIdentity identity,
        ResponseMeta meta,
        bool whileWaiting
    )
    {
        var error = new SearchDeletedException(
            Messages.Deleted(searchId, identity, whileWaiting, now())
        )
        {
            IdempotencyKey = key,
        };
        Fill(error, meta, null, searchId);
        return error;
    }

    internal static void Fill(
        AlsoAskedException error,
        ResponseMeta? meta,
        double? retryAfterMilliseconds,
        string? searchId
    )
    {
        error.RequestId = meta?.RequestId;
        error.RayId = meta?.RayId;
        error.Credits = meta?.Credits;
        error.RateLimit = meta?.RateLimit;
        error.RetryAfter = retryAfterMilliseconds is { } wait
            ? TimeSpan.FromMilliseconds(Math.Min(wait, TimeSpan.FromDays(365).TotalMilliseconds))
            : null;
        error.SearchId = searchId;
    }

    private static (ResponseMeta Meta, RequestIdentity Identity) WithBodyRayId(
        ResponseMeta meta,
        RequestIdentity identity,
        TypedBody body
    )
    {
        if (meta.RayId is not null || body.RayId is null)
        {
            return (meta, identity);
        }

        var refined = new ResponseMeta
        {
            RequestId = meta.RequestId,
            RayId = body.RayId,
            Credits = meta.Credits,
            RateLimit = meta.RateLimit,
            IdempotencyKey = meta.IdempotencyKey,
            Replayed = meta.Replayed,
        };
        if (identity.RayIds.Count > 0)
        {
            return (refined, identity);
        }

        return (
            refined,
            new RequestIdentity
            {
                RequestIds = identity.RequestIds,
                RayIds = [body.RayId],
                Method = identity.Method,
                Path = identity.Path,
                LastResponseAt = identity.LastResponseAt,
                LastAttemptAt = identity.LastAttemptAt,
            }
        );
    }

    private static bool IsRetryable(Reply reply, string? bodyType)
    {
        if (bodyType is null)
        {
            return reply.Status == 429 || Policy.IsRetryableServerStatus(reply.Status);
        }

        if (bodyType is "rate_limit_exceeded" or "internal_server")
        {
            return true;
        }

        return !IsTypedClass(bodyType) && Policy.IsRetryableServerStatus(reply.Status);
    }

    private static bool IsTypedClass(string bodyType) =>
        bodyType
            is "missing_api_key"
                or "api_access_disabled"
                or "invalid_api_key"
                or "insufficient_plan"
                or "insufficient_credits"
                or "invalid_body"
                or "not_found"
                or "unknown_endpoint"
                or "method_not_allowed"
                or "validation"
                or "idempotency_key_mismatch";

    private static ApiException Create(
        string? bodyType,
        Reply reply,
        TypedBody body,
        string message
    )
    {
        switch (bodyType)
        {
            case "missing_api_key" or "api_access_disabled" or "invalid_api_key":
                return new AuthenticationException(message);
            case "insufficient_plan":
                return new InsufficientPlanException(message);
            case "insufficient_credits":
                return new InsufficientCreditsException(message);
            case "invalid_body":
                return new BadRequestException(message);
            case "not_found":
                return new NotFoundException(message);
            case "unknown_endpoint":
                return new UnknownEndpointException(message);
            case "method_not_allowed":
                return new MethodNotAllowedException(message) { Allow = reply.Header("Allow") };
            case "validation":
                return new ValidationException(message) { FieldErrors = body.Errors };
            case "idempotency_key_mismatch":
                return new IdempotencyKeyMismatchException(message);
            case "rate_limit_exceeded":
                return new RateLimitException(message);
            case "internal_server":
                return new ServerException(message);
            default:
                return reply.Status == 429 && bodyType is null
                    ? new RateLimitException(message)
                    : new ApiException(message);
        }
    }

    private static string Seconds(double milliseconds) =>
        Math.Ceiling(milliseconds / 1000).ToString("0", CultureInfo.InvariantCulture);

    private static string UntypedMessage(Reply reply, TypedBody body, double? retryAfter)
    {
        var status = reply.Status;
        var text = status.ToString(CultureInfo.InvariantCulture);
        var contentType = reply.Header("Content-Type");
        if (body.IsObject && body.StatusIsNumber)
        {
            var code = body.ErrorCode ?? "unknown";
            var ray = reply.Header("CF-Ray") ?? body.RayId ?? "unknown";
            if (status == 429 && retryAfter is { } wait)
            {
                return $"Cloudflare returned error {code} ({text}). Ray ID {ray}. Retry after {Seconds(wait)} seconds.";
            }

            return $"Cloudflare returned error {code} ({text}). Ray ID {ray}.";
        }

        if (body.IsObject && body.Message is not null)
        {
            return body.Message;
        }

        if (status is 404 or 405)
        {
            return $"The AlsoAsked API didn't send this {text} response. Check the base URL and the HTTP method.";
        }

        if (status == 403)
        {
            return $"The request was blocked before it reached the AlsoAsked API ({text}, {contentType ?? "no content type"}).";
        }

        if (contentType is null)
        {
            return $"The AlsoAsked API returned {text} with an empty body.";
        }

        return $"The AlsoAsked API returned {text} with a {contentType} body.";
    }

    private static string TrailingHint(
        string? bodyType,
        string? typedMessage,
        TypedBody body,
        Reply reply,
        double? retryAfter
    )
    {
        if (bodyType == "unknown_endpoint")
        {
            return $" Check that the base URL includes the API version, for example {Defaults.LiveBaseUrl}.";
        }

        var rateLimited =
            bodyType is "rate_limit_exceeded" || (bodyType is null && reply.Status == 429);
        if (!rateLimited)
        {
            return string.Empty;
        }

        var statesWait =
            typedMessage is null
            && reply.Status == 429
            && retryAfter is not null
            && body.StatusIsNumber;
        if (statesWait)
        {
            return string.Empty;
        }

        return retryAfter is { } wait
            ? $" Retry after {Seconds(wait)} seconds."
            : " The response had no Retry-After; wait before retrying.";
    }
}

/// <summary>Details for an unexpected-response error.</summary>
internal sealed class UnexpectedDetail
{
    internal Exception? Cause { get; init; }

    /// <summary>Gets the key a POST must be resent with, named in the message.</summary>
    internal string? ResendKey { get; init; }

    /// <summary>Gets the identity to report, when the caller has already refined it.</summary>
    internal RequestIdentity? Identity { get; init; }
}
