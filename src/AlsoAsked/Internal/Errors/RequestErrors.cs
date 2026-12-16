using System;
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
    private readonly Func<DateTimeOffset> now;
    private readonly string apiKey;

    internal RequestErrors(Func<DateTimeOffset> now, string apiKey)
    {
        this.now = now;
        this.apiKey = apiKey;
    }

    private ErrorContext Context(
        ResponseMeta? meta,
        double? retryAfterMilliseconds,
        string? searchId,
        bool retryable = false,
        string? requestId = null
    ) =>
        new(
            ScrubMeta(meta),
            retryAfterMilliseconds,
            searchId,
            retryable,
            text => Messages.ScrubException(text, apiKey),
            requestId is null ? null : Scrub(requestId)
        );

    private ResponseMeta? ScrubMeta(ResponseMeta? meta) =>
        meta is null
            ? null
            : new ResponseMeta
            {
                RequestId = meta.RequestId is null ? null : Scrub(meta.RequestId),
                RayId = meta.RayId is null ? null : Scrub(meta.RayId),
                Credits = meta.Credits,
                RateLimit = meta.RateLimit,
                IdempotencyKey = meta.IdempotencyKey,
                Replayed = meta.Replayed,
            };

    /// <summary>
    /// Returns the ID of the search an error of this exchange can't be retried for, or null: a poll of
    /// <c>PerformSearchAsync</c> found the search created, and a second call would create and charge another.
    /// </summary>
    private static string? CreatedSearchId(Exchange exchange) =>
        exchange.Spec.Search is { Poll: true, State.Performing: true } ? exchange.SearchId : null;

    private static RequestHistory HistoryOf(
        RequestIdentity identity,
        Exchange exchange,
        string? key
    ) => new(identity.RequestIds, identity.RayIds, exchange.AttemptNumber, key);

    /// <summary>
    /// Returns the metadata and Retry-After an error carries: those of the response it ended on, or for an error
    /// without one, those of the request's last response, whose Retry-After counts from when it arrived.
    /// </summary>
    private (ResponseMeta? Meta, double? RetryAfter) Answer(
        Exchange exchange,
        Reply? reply,
        string? key
    )
    {
        if (reply is not null)
        {
            return (MetaOf(reply.Scrubbed(Scrub), key), RetryAfter(reply));
        }

        var last = exchange.LastReply;
        return last is null
            ? (null, null)
            : (
                MetaOf(last.Scrubbed(Scrub), key),
                ReplyReader.ParseRetryAfter(last, last.ArrivedAt)
            );
    }

    /// <summary>Replaces the client's own API key in text that came from outside the SDK.</summary>
    private string Scrub(string text) => Messages.Scrub(text, apiKey);

    /// <summary>
    /// Returns the response's metadata, with the search's key and whether the server replayed it: only an
    /// <c>Idempotent-Replayed</c> that is <c>true</c>, trimmed of spaces and tabs and in any case, counts.
    /// </summary>
    internal static ResponseMeta MetaOf(Reply reply, string? key)
    {
        var meta = ReplyReader.BuildMeta(
            reply,
            key,
            string.Equals(
                reply.Header("Idempotent-Replayed")?.Trim(' ', '\t'),
                "true",
                StringComparison.OrdinalIgnoreCase
            )
        );
        return meta.RayId is null && reply.ObservedRayId is { } rayId
            ? meta.With(rayId: rayId)
            : meta;
    }

    /// <summary>Returns the parsed Retry-After, in milliseconds.</summary>
    internal double? RetryAfter(Reply reply) => ReplyReader.ParseRetryAfter(reply, now());

    /// <summary>
    /// Builds the contract's error for a response that isn't a success: after an ambiguous POST /search, the
    /// outcome-unknown error with the response's own error as its cause, unless the response proves no search exists.
    /// </summary>
    internal Exception ErrorFor(Reply reply, Exchange exchange)
    {
        var (error, identity, provesNoSearch) = ResponseError(reply, exchange);
        var pending = exchange.AmbiguousPost;
        return pending is null || provesNoSearch
            ? error
            : OutcomeUnknown(exchange, pending, reply, error, identity);
    }

    /// <summary>
    /// Builds a response's own error, never wrapped: the error, the identity it reports and whether the response
    /// proves that a POST /search created no search.
    /// </summary>
    private (Exception Error, RequestIdentity Identity, bool ProvesNoSearch) ResponseError(
        Reply reply,
        Exchange exchange
    )
    {
        var spec = exchange.Spec;
        var identity = exchange.Identity();
        var createdSearchId = CreatedSearchId(exchange);
        if (reply.IsRedirect)
        {
            var redirect = Unexpected(
                reply,
                exchange,
                new UnexpectedDetail { Identity = identity }
            );
            return (redirect, identity, false);
        }

        // The server's text is shown scrubbed of the client's key; what decides the error (its type, status and
        // Retry-After) is read from the response as it came.
        var shown = reply.Scrubbed(Scrub);
        var body = shown.Typed;
        var bodyType = body.Type;
        var known = ErrorTypes.Find(bodyType);
        var retryAfter = RetryAfter(reply);
        var meta = MetaOf(shown, spec.MetaIdempotencyKey);
        identity = identity.Scrubbed(Scrub);
        var retryable = createdSearchId is null && IsRetryable(reply, bodyType, known);

        var typedMessage = bodyType is null ? null : body.Message;
        var message =
            (typedMessage ?? UntypedMessage(shown, body, retryAfter))
            + TrailingHint(bodyType, typedMessage, body, reply, retryAfter)
            + Messages.RequestSuffix(
                identity,
                now(),
                // A search that is gone from the history can't be waited for.
                known?.Wire == "not_found"
                && reply.Status != 429
                    ? null
                    : createdSearchId
            );
        exchange.SearchState?.RememberResponse(meta, identity);
        var detail = new ApiDetail(
            Context(meta, retryAfter, exchange.SearchId, retryable, identity.LastRequestId),
            HistoryOf(identity, exchange, spec.MetaIdempotencyKey),
            reply.Status,
            ScrubOrNull(bodyType),
            bodyType is null ? shown.Header("Content-Type") : null,
            bodyType is null ? Messages.BodyExcerpt(reply.Body, apiKey) : null,
            spec.IteratorPage
        );
        var error = Create(known, message, detail, shown, body);
        return (error, identity, known?.ProvesNoSearchAt == reply.Status);
    }

    /// <summary>Builds the error for a response the SDK can't use: a 3xx, or a body that doesn't decode.</summary>
    internal UnexpectedResponseException Unexpected(
        Reply reply,
        Exchange exchange,
        UnexpectedDetail detail
    )
    {
        var spec = exchange.Spec;
        var shown = reply.Scrubbed(Scrub);
        var identity = (detail.Identity ?? exchange.Identity()).Scrubbed(Scrub);
        var encoding = detail.Encoding is null ? null : Scrub(detail.Encoding);
        var message = reply.IsRedirect
            ? Messages.Redirect(shown, identity, now(), CreatedSearchId(exchange))
            : Messages.DecodeFailure(
                reply.Status,
                identity,
                detail.ResendKey,
                now(),
                encoding,
                CreatedSearchId(exchange)
            );
        return new UnexpectedResponseException(
            message,
            Context(
                MetaOf(shown, spec.MetaIdempotencyKey),
                RetryAfter(reply),
                exchange.SearchId,
                requestId: identity.LastRequestId
            ),
            HistoryOf(identity, exchange, spec.MetaIdempotencyKey),
            reply.Status,
            shown.Header("Content-Type"),
            Messages.BodyExcerpt(reply.Body, apiKey),
            shown.Header("Location"),
            detail.Cause
        );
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
            var attempted = exchange.AttemptNumber > 0;
            var (meta, retryAfter) = Answer(exchange, reply, spec.MetaIdempotencyKey);
            return WaitTimeoutError(
                knownId,
                spec.MetaIdempotencyKey,
                state?.LastSearch,
                attempted ? exchange.Identity() : state?.LastIdentity,
                // Before this request's first attempt the last response is the previous request's; after one, it is
                // this request's last response, and a request that got none carries none.
                attempted ? meta : state?.LastMeta,
                attempted ? retryAfter : null
            );
        }

        var pending = exchange.AmbiguousPost;
        if (pending is not null)
        {
            return OutcomeUnknown(exchange, pending, reply, LastAttemptError(exchange));
        }

        if (reply is { Status: 429 })
        {
            return ErrorFor(reply, exchange);
        }

        var identity = exchange.Identity().Scrubbed(Scrub);
        var (lastMeta, lastRetryAfter) = Answer(exchange, null, spec.MetaIdempotencyKey);
        return new ApiTimeoutException(
            Messages.Deadline(identity, now()),
            Context(
                lastMeta,
                lastRetryAfter,
                null,
                retryable: true,
                requestId: identity.LastRequestId
            ),
            HistoryOf(identity, exchange, spec.MetaIdempotencyKey)
        );
    }

    /// <summary>
    /// Returns the error the last attempt ended with, the cause of an outcome-unknown error that a bound ends: its
    /// response's own error, or the connection error of an attempt that got no whole response.
    /// </summary>
    private Exception LastAttemptError(Exchange exchange)
    {
        // An ambiguous POST has sent at least one attempt.
        var sent = exchange.LastSent!;
        return sent.Kind == SentKind.Whole
            ? ResponseError(sent.Reply!, exchange).Error
            : ConnectionError(exchange, sent);
    }

    /// <summary>Builds the error of an attempt that got no whole response, once the retries are used up.</summary>
    internal Exception Connection(Exchange exchange, Sent sent)
    {
        var failure = ConnectionError(exchange, sent);
        var pending = exchange.AmbiguousPost;
        return pending is null ? failure : OutcomeUnknown(exchange, pending, null, failure);
    }

    /// <summary>Builds the connection or timeout error of an attempt that got no whole response, never wrapped.</summary>
    private ApiConnectionException ConnectionError(Exchange exchange, Sent sent)
    {
        var spec = exchange.Spec;
        var (meta, retryAfter) = Answer(exchange, null, spec.MetaIdempotencyKey);
        var identity = exchange.Identity().Scrubbed(Scrub);
        var createdSearchId = CreatedSearchId(exchange);
        var message = Messages.Connection(sent.TimedOut, identity, now(), createdSearchId);
        var context = Context(
            meta,
            retryAfter,
            exchange.SearchId,
            retryable: createdSearchId is null,
            requestId: identity.LastRequestId
        );
        var history = HistoryOf(identity, exchange, spec.MetaIdempotencyKey);
        return sent.TimedOut
            ? new ApiTimeoutException(message, context, history, sent.Error)
            : new ApiConnectionException(message, context, history, sent.Error);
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
        var who = (identity ?? exchange.Identity()).Scrubbed(Scrub);
        var state = pending.State;
        // The 409 template follows the last response of the exchange: a later attempt that got no response leaves
        // the earlier typed 409 in place, while any other last response uses the generic template.
        var lastResponse = reply ?? exchange.LastReply;
        var conflict =
            lastResponse is { Status: 409 }
            && lastResponse.Typed.Type == "idempotency_key_in_progress";
        var message = Messages.OutcomeUnknown(
            pending.Key,
            state.FirstSentAt,
            conflict,
            exchange.AttemptNumber,
            who,
            now()
        );
        var (meta, retryAfter) = Answer(exchange, reply, pending.Key);
        return new SearchOutcomeUnknownException(
            message,
            Context(meta, retryAfter, state.SearchId, requestId: who.LastRequestId),
            HistoryOf(who, exchange, pending.Key),
            pending.Key,
            state.SearchInputs,
            state.FirstSentAt,
            state.FirstSentAt.AddMilliseconds(Defaults.IdempotencyKeyRetention),
            cause
        );
    }

    /// <summary>Builds the error for a wait that outlived its bound.</summary>
    internal SearchWaitTimeoutException WaitTimeoutError(
        string searchId,
        string? key,
        Search? lastSearch,
        RequestIdentity? identity,
        ResponseMeta? meta,
        double? retryAfter
    ) => WaitTimeout(searchId, key, lastSearch, identity?.Scrubbed(Scrub), meta, retryAfter);

    private SearchWaitTimeoutException WaitTimeout(
        string searchId,
        string? key,
        Search? lastSearch,
        RequestIdentity? scrubbed,
        ResponseMeta? meta,
        double? retryAfter
    ) =>
        new(
            Messages.WaitTimeout(searchId, scrubbed, now()),
            Context(meta, retryAfter, searchId, requestId: scrubbed?.LastRequestId),
            lastSearch,
            key
        );

    /// <summary>Builds the error for a search that is deleted.</summary>
    internal SearchDeletedException DeletedError(
        string searchId,
        string? key,
        RequestIdentity identity,
        ResponseMeta meta,
        bool whileWaiting
    )
    {
        var scrubbed = identity.Scrubbed(Scrub);
        return new(
            Messages.Deleted(searchId, scrubbed, whileWaiting, now()),
            Context(meta, null, searchId, requestId: scrubbed.LastRequestId),
            key
        );
    }

    private static bool IsRetryable(Reply reply, string? bodyType, ErrorType? known)
    {
        // Every 429 is a rate limit, whatever its body says.
        if (bodyType is null || reply.Status == 429)
        {
            return reply.Status == 429 || Policy.IsRetryableServerStatus(reply.Status);
        }

        // A type the SDK knows is retryable by its type; one it doesn't know by its HTTP status.
        return known?.Retryable ?? Policy.IsRetryableServerStatus(reply.Status);
    }

    private static ApiException Create(
        ErrorType? known,
        string message,
        ApiDetail detail,
        Reply reply,
        TypedBody body
    )
    {
        // A 429 is a RateLimitException whatever its type: none, one the SDK doesn't know, or another known type
        // (errors.json statusClasses); the type stays as the body gave it.
        if (reply.Status == 429)
        {
            return new RateLimitException(message, detail);
        }

        return known is null
            ? new ApiException(message, detail)
            : known.Create(message, detail, reply, body);
    }

    private string? ScrubOrNull(string? text) => text is null ? null : Scrub(text);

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
            var ray = reply.ObservedRayId ?? "unknown";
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
        var rateLimited = bodyType is "rate_limit_exceeded" || reply.Status == 429;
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

    /// <summary>Gets the <c>Content-Encoding</c> the SDK can't decode, named in the message, or null.</summary>
    internal string? Encoding { get; init; }

    /// <summary>Gets the key a POST must be resent with, named in the message.</summary>
    internal string? ResendKey { get; init; }

    /// <summary>Gets the identity to report, when the caller has already refined it.</summary>
    internal RequestIdentity? Identity { get; init; }
}
