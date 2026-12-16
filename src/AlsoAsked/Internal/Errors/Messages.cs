using System;
using System.Globalization;
using System.Text;
using AlsoAsked.Internal.Configuration;
using AlsoAsked.Internal.Http;
using AlsoAsked.Internal.Requests;

namespace AlsoAsked.Internal.Errors;

/// <summary>The text of every error message the SDK builds (CONTRACT.md: Errors, message templates).</summary>
internal static class Messages
{
    private const string RedactedKey = "[redacted]";
    private const int MinimumScrubbedKeyLength = 8;
    private const double MillisecondsPerMinute = 60_000;
    private const double MillisecondsPerHour = 3_600_000;

    /// <summary>Formats a time as RFC 3339 in UTC, to the second.</summary>
    internal static string Rfc3339(DateTimeOffset time) =>
        time.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);

    /// <summary>Returns the safe-resend call, written the way this SDK is called.</summary>
    internal static string PerformWithKey(string key) =>
        $"PerformSearchAsync(terms, new SearchOptions {{ IdempotencyKey = \"{key}\" }})";

    /// <summary>Replaces every occurrence of the client's own API key in text from outside the SDK.</summary>
    internal static string Scrub(string text, string apiKey)
    {
        if (apiKey.Length == 0 || text.IndexOf(apiKey, StringComparison.Ordinal) < 0)
        {
            return text;
        }

        // Keep an existing redaction marker intact, so scrubbing the same value twice (including for a short key
        // that appears inside the marker) doesn't rewrite it again.
        var builder = new StringBuilder(text.Length);
        var index = 0;
        while (index < text.Length)
        {
            var marker = text.IndexOf(RedactedKey, index, StringComparison.Ordinal);
            var end = marker < 0 ? text.Length : marker;
            if (end > index)
            {
                builder.Append(
                    string.Join(
                        RedactedKey,
                        text.Substring(index, end - index).Split([apiKey], StringSplitOptions.None)
                    )
                );
            }

            if (marker < 0)
            {
                break;
            }

            builder.Append(RedactedKey);
            index = marker + RedactedKey.Length;
        }

        return builder.ToString();
    }

    /// <summary>
    /// Replaces the client's own API key in the text of an exception and its cause chain. A key shorter than eight
    /// characters is left alone: it would mangle the SDK's own text, and no key the API issues is that short.
    /// </summary>
    internal static string ScrubException(string text, string apiKey) =>
        apiKey.Length < MinimumScrubbedKeyLength ? text : Scrub(text, apiKey);

    /// <summary>Returns the first characters of a body, decoded as UTF-8 with replacement, without the API key.</summary>
    internal static string BodyExcerpt(byte[] body, string apiKey)
    {
        // The excerpt is the first 500 code points of the scrubbed text, at most 1,000 UTF-16 characters. A key of
        // K characters becomes 10, so those come from at most 1,000 x max(1, ceil(K / 10)) characters of the body,
        // and the window adds one more key length: a key cut by its end then lies after the excerpt. Four bytes
        // hold a character at most.
        var characters =
            (2L * Defaults.BodyExcerptLimit * Math.Max(1, (apiKey.Length + 9) / 10))
            + apiKey.Length
            + 1;
        var length = (int)Math.Min(body.Length, (characters * 4) + 4);
        return TakeCodePoints(
            Scrub(Encoding.UTF8.GetString(body, 0, length), apiKey),
            Defaults.BodyExcerptLimit
        );
    }

    /// <summary>Returns the call that keeps waiting for a search, written the way this SDK is called.</summary>
    internal static string WaitForSearchCall(string searchId) =>
        $"WaitForSearchAsync(\"{searchId}\")";

    /// <summary>
    /// Returns the sentences appended to an error message, beginning with a space: for an error
    /// <c>PerformSearchAsync</c> raises once the search exists, the search-known sentence, then the request-identifying
    /// one.
    /// </summary>
    internal static string RequestSuffix(
        RequestIdentity identity,
        DateTimeOffset now,
        string? createdSearchId = null
    ) =>
        (
            createdSearchId is null
                ? string.Empty
                : $" Search {createdSearchId} was created. To keep waiting for it, call {WaitForSearchCall(createdSearchId)}; don't perform it again."
        ) + IdentitySuffix(identity, now);

    private static string IdentitySuffix(RequestIdentity identity, DateTimeOffset now)
    {
        var where = $"{identity.Method} {identity.Path}";
        if (identity.RequestIds.Count > 0)
        {
            return $" Request IDs: {string.Join(", ", identity.RequestIds)}.";
        }

        if (identity.RayIds.Count > 0)
        {
            var when = Rfc3339(identity.LastResponseAt ?? identity.LastAttemptAt ?? now);
            return $" No request ID; Ray ID {identity.RayIds[identity.RayIds.Count - 1]}, last response at {when}, {where}.";
        }

        if (identity.LastResponseAt is { } responseAt)
        {
            return $" No request ID; last response at {Rfc3339(responseAt)}, {where}.";
        }

        if (identity.LastAttemptAt is { } attemptAt)
        {
            return $" No response; last attempt sent at {Rfc3339(attemptAt)}, {where}.";
        }

        return $" No request was sent, {where}.";
    }

    /// <summary>Builds the outcome-unknown message with the safe-resend instruction.</summary>
    internal static string OutcomeUnknown(
        string key,
        DateTimeOffset firstSentAt,
        bool conflict,
        int attempts,
        RequestIdentity identity,
        DateTimeOffset now
    )
    {
        var retryBefore = Rfc3339(firstSentAt.AddMilliseconds(Defaults.IdempotencyKeyRetention));
        var lead = $"No usable response from POST /search after {AttemptsPhrase(attempts)}";
        var minutes = (Defaults.IdempotencyKeyClaimTimeout / MillisecondsPerMinute).ToString(
            CultureInfo.InvariantCulture
        );
        var detail = conflict
            ? $": another request is still using the idempotency key. The search may have been created and charged. The key becomes usable again within {minutes} minutes."
            : ". The search may have been created and charged.";
        var ask = conflict
            ? "To get the search without paying twice, call"
            : "To get it without paying twice, call";
        var resend =
            $"{PerformWithKey(key)} again before {retryBefore}, with the same terms in the same order and the same options.";
        return $"{lead}{detail} {ask} {resend}{RequestSuffix(identity, now)}";
    }

    /// <summary>Builds the message of a call whose time limit passed before a response arrived.</summary>
    internal static string Deadline(RequestIdentity identity, DateTimeOffset now) =>
        $"The call's time limit passed before a response arrived.{RequestSuffix(identity, now)}";

    /// <summary>Builds the message of an attempt that got no whole response.</summary>
    internal static string Connection(
        bool timedOut,
        RequestIdentity identity,
        DateTimeOffset now,
        string? createdSearchId = null
    ) =>
        (timedOut ? "The request timed out." : "No response from the AlsoAsked API.")
        + RequestSuffix(identity, now, createdSearchId);

    /// <summary>Builds the message of a 3xx response, or of a redirect an injected client followed.</summary>
    internal static string Redirect(
        Reply reply,
        RequestIdentity identity,
        DateTimeOffset now,
        string? createdSearchId = null
    )
    {
        if (reply.FollowedFrom is { } sentHost && reply.FollowedTo is { } finalHost)
        {
            return $"An injected HttpClient followed a redirect from {sentHost} to {finalHost}; its API key was sent to the other host. Set AllowAutoRedirect = false on its handler."
                + RequestSuffix(identity, now, createdSearchId);
        }

        var location = reply.Header("Location");
        return (
                location is null
                    ? "The API redirected without a Location header; redirects are never followed."
                    : $"The API redirected to {location}; redirects are never followed."
            ) + RequestSuffix(identity, now, createdSearchId);
    }

    /// <summary>Builds the message of a wait that outlived its bound.</summary>
    internal static string WaitTimeout(
        string searchId,
        RequestIdentity? identity,
        DateTimeOffset now
    ) =>
        $"Search {searchId} is still running. Call {WaitForSearchCall(searchId)} to keep waiting; don't perform it again."
        + (identity is null ? string.Empty : RequestSuffix(identity, now));

    /// <summary>Builds the message of a search that is deleted.</summary>
    internal static string Deleted(
        string searchId,
        RequestIdentity identity,
        bool whileWaiting,
        DateTimeOffset now
    )
    {
        var text = whileWaiting
            ? $"Search {searchId} was deleted while waiting for it. Perform a new search to get results."
            : $"Search {searchId} was deleted. Perform a new search with a new IdempotencyKey.";
        return text + RequestSuffix(identity, now);
    }

    /// <summary>Builds the message of a response whose body doesn't decode, or whose encoding the SDK can't read.</summary>
    internal static string DecodeFailure(
        int status,
        RequestIdentity identity,
        string? resendKey,
        DateTimeOffset now,
        string? encoding = null,
        string? createdSearchId = null
    )
    {
        var code = status.ToString(CultureInfo.InvariantCulture);
        var problem = encoding is null
            ? "a body that doesn't decode"
            : $"a Content-Encoding the SDK can't decode ({encoding})";
        if (resendKey is not null)
        {
            var hours = (Defaults.IdempotencyKeyRetention / MillisecondsPerHour).ToString(
                CultureInfo.InvariantCulture
            );
            return $"POST /search returned {code} with {problem}, after an attempt whose outcome was unknown. The search may have been created and charged. To get it without paying twice, call {PerformWithKey(resendKey)} again within {hours} hours of the first attempt, with the same terms in the same order and the same options.{RequestSuffix(identity, now)}";
        }

        return $"The AlsoAsked API returned HTTP {code} with {problem}.{RequestSuffix(identity, now, createdSearchId)}";
    }

    private static string AttemptsPhrase(int attempts) =>
        attempts == 1 ? "1 attempt" : $"{attempts.ToString(CultureInfo.InvariantCulture)} attempts";

    private static string TakeCodePoints(string text, int count)
    {
        var builder = new StringBuilder();
        var taken = 0;
        var index = 0;
        while (index < text.Length && taken < count)
        {
            var width = char.IsHighSurrogate(text[index]) && index + 1 < text.Length ? 2 : 1;
            builder.Append(text, index, width);
            index += width;
            taken++;
        }

        return builder.ToString();
    }
}
