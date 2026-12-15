using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace AlsoAsked.Internal.Http;

/// <summary>What an error body says: its string <c>status</c>, its message and the other fields errors use.</summary>
internal sealed class TypedBody
{
    internal static readonly TypedBody None = new();

    /// <summary>Gets the string <c>status</c>, or null when the body isn't an object with one.</summary>
    internal string? Type { get; init; }

    /// <summary>Gets a value indicating whether the body is a JSON object.</summary>
    internal bool IsObject { get; init; }

    /// <summary>Gets a value indicating whether <c>status</c> is a number (RFC 9457 from Cloudflare).</summary>
    internal bool StatusIsNumber { get; init; }

    /// <summary>Gets the string <c>message</c>, or null.</summary>
    internal string? Message { get; init; }

    /// <summary>Gets <c>error_code</c> as text when it is a number or a string, else null.</summary>
    internal string? ErrorCode { get; init; }

    /// <summary>Gets <c>ray_id</c> when it is a string, else null.</summary>
    internal string? RayId { get; init; }

    /// <summary>Gets a value indicating whether <c>deleted</c> is the boolean true.</summary>
    internal bool Deleted { get; init; }

    /// <summary>Gets the body's <c>errors</c> list.</summary>
    internal IReadOnlyList<FieldError> Errors { get; init; } = [];

    /// <summary>Returns the body with its text passed through <paramref name="scrub"/>; the status string stays as it is.</summary>
    /// <param name="scrub">Removes the client's API key from text.</param>
    /// <returns>The scrubbed body.</returns>
    internal TypedBody Scrubbed(Func<string, string> scrub) =>
        new()
        {
            Type = Type,
            IsObject = IsObject,
            StatusIsNumber = StatusIsNumber,
            Message = Message is null ? null : scrub(Message),
            ErrorCode = ErrorCode is null ? null : scrub(ErrorCode),
            RayId = RayId is null ? null : scrub(RayId),
            Deleted = Deleted,
            Errors =
            [
                .. Errors.Select(error => new FieldError
                {
                    Field = error.Field is null ? null : scrub(error.Field),
                    Message = scrub(error.Message),
                }),
            ],
        };

    /// <summary>Parses a body leniently, as any JSON value.</summary>
    internal static TypedBody Parse(byte[] body)
    {
        try
        {
            using var document = JsonDocument.Parse(body);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return None;
            }

            var status = Property(root, "status");
            return new TypedBody
            {
                Type = Text(status),
                IsObject = true,
                StatusIsNumber = status.ValueKind == JsonValueKind.Number,
                Message = Text(Property(root, "message")),
                ErrorCode = ErrorCodeText(Property(root, "error_code")),
                RayId = RayIdText(Property(root, "ray_id")),
                Deleted = Property(root, "deleted").ValueKind == JsonValueKind.True,
                Errors = ReadFieldErrors(Property(root, "errors")),
            };
        }
        catch (JsonException)
        {
            return None;
        }
    }

    private static JsonElement Property(JsonElement root, string name) =>
        root.TryGetProperty(name, out var value) ? value : default;

    private static string? Text(JsonElement value) =>
        value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static string? ErrorCodeText(JsonElement value) =>
        value.ValueKind switch
        {
            JsonValueKind.String => value.GetString(),
            JsonValueKind.Number => value.GetRawText(),
            _ => null,
        };

    private static string? RayIdText(JsonElement value) =>
        value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static List<FieldError> ReadFieldErrors(JsonElement value)
    {
        var errors = new List<FieldError>();
        if (value.ValueKind != JsonValueKind.Array)
        {
            return errors;
        }

        foreach (var item in value.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            string? field = null;
            var text = string.Empty;
            foreach (var property in item.EnumerateObject())
            {
                if (property.Name == "field" && property.Value.ValueKind == JsonValueKind.String)
                {
                    field = property.Value.GetString();
                }
                else if (
                    property.Name == "message"
                    && property.Value.ValueKind == JsonValueKind.String
                )
                {
                    text = property.Value.GetString() ?? string.Empty;
                }
            }

            errors.Add(new FieldError { Field = field, Message = text });
        }

        return errors;
    }
}

/// <summary>One HTTP response, with its body read.</summary>
internal sealed class Reply
{
    private TypedBody? typed;

    internal Reply(
        int status,
        IReadOnlyList<KeyValuePair<string, string>> headers,
        byte[] body,
        DateTimeOffset arrivedAt
    )
    {
        Status = status;
        Headers = headers;
        Body = body;
        ArrivedAt = arrivedAt;
    }

    internal int Status { get; }

    internal IReadOnlyList<KeyValuePair<string, string>> Headers { get; }

    internal byte[] Body { get; }

    internal DateTimeOffset ArrivedAt { get; }

    /// <summary>Gets the host the request was sent to when an injected client followed a redirect, or null.</summary>
    internal string? FollowedFrom { get; init; }

    /// <summary>Gets the host the response came from after an injected client followed a redirect, or null.</summary>
    internal string? FollowedTo { get; init; }

    /// <summary>Returns the response with the text of its headers passed through <paramref name="scrub"/>.</summary>
    /// <param name="scrub">Removes the client's API key from text.</param>
    /// <returns>The response; its body bytes are shared.</returns>
    internal Reply Scrubbed(Func<string, string> scrub)
    {
        var copy = new Reply(
            Status,
            [
                .. Headers.Select(pair => new KeyValuePair<string, string>(
                    pair.Key,
                    scrub(pair.Value)
                )),
            ],
            Body,
            ArrivedAt
        )
        {
            FollowedFrom = FollowedFrom is null ? null : scrub(FollowedFrom),
            FollowedTo = FollowedTo is null ? null : scrub(FollowedTo),
        };
        copy.typed = Typed.Scrubbed(scrub);
        return copy;
    }

    /// <summary>Gets the body as an error body, parsed once.</summary>
    internal TypedBody Typed => typed ??= TypedBody.Parse(Body);

    /// <summary>Gets the <c>Content-Encoding</c> the SDK can't decode (anything but gzip and identity), or null.</summary>
    internal string? UnreadableEncoding
    {
        get
        {
            var value = Header("Content-Encoding")?.Trim();
            return
                value is { Length: > 0 }
                && !IsGzip(value)
                && !string.Equals(value, "identity", StringComparison.OrdinalIgnoreCase)
                ? value
                : null;
        }
    }

    /// <summary>Returns whether a <c>Content-Encoding</c> value is gzip alone; a layered one such as <c>gzip, br</c> isn't.</summary>
    /// <param name="value">The header value.</param>
    /// <returns>Whether the SDK decodes it.</returns>
    internal static bool IsGzip(string value) =>
        string.Equals(value.Trim(), "gzip", StringComparison.OrdinalIgnoreCase)
        || string.Equals(value.Trim(), "x-gzip", StringComparison.OrdinalIgnoreCase);

    /// <summary>Gets a value indicating whether the status is a 3xx, which the SDK never follows.</summary>
    internal bool IsRedirect => Status is >= 300 and < 400;

    /// <summary>Gets the <c>X-Request-Id</c>, or null when it is missing, empty or holds a comma (repeats joined).</summary>
    internal string? RequestId => Identifier("X-Request-Id");

    /// <summary>Gets the <c>CF-Ray</c>, or null when it is missing, empty or holds a comma (repeats joined).</summary>
    internal string? RayId => Identifier("CF-Ray");

    /// <summary>
    /// Gets the Ray ID an error reports: the usable <c>CF-Ray</c> header, or for an error response the Cloudflare JSON
    /// body's <c>ray_id</c> when it is a non-empty string without a comma and no usable header was sent. A 2xx body's
    /// <c>ray_id</c> is not a response Ray ID.
    /// </summary>
    internal string? ObservedRayId =>
        RayId ?? (Status >= 300 ? UsableIdentifier(Typed.RayId) : null);

    /// <summary>
    /// Returns the value of a header, matched case-insensitively, or null when it is missing or occurs more than once:
    /// a repeated header counts as missing (CONTRACT.md, "Responses").
    /// </summary>
    internal string? Header(string name)
    {
        string? found = null;
        foreach (var pair in Headers)
        {
            if (string.Equals(pair.Key, name, StringComparison.OrdinalIgnoreCase))
            {
                if (found is not null)
                {
                    return null;
                }

                found = pair.Value;
            }
        }

        return found;
    }

    // A stack that joins a repeated header gives one value with a comma, which no request or Ray ID holds.
    private string? Identifier(string name) => UsableIdentifier(Header(name));

    private static string? UsableIdentifier(string? value) =>
        string.IsNullOrEmpty(value) || value!.IndexOf(',') >= 0 ? null : value;
}

/// <summary>Reads the metadata the headers carry.</summary>
internal static class ReplyReader
{
    private const long MaxSafeInteger = 9_007_199_254_740_991;
    private const long MaxResetSeconds = 253_402_300_799;

    // Every Retry-After delay is clamped to 365 days before it is used or reported.
    private const long MaxRetryAfterSeconds = 31_536_000;

    private static readonly TimeSpan RegexTimeout = TimeSpan.FromSeconds(1);

    private static readonly Regex Digits = new(
        "^[0-9]+\\z",
        RegexOptions.CultureInvariant,
        RegexTimeout
    );
    private static readonly Regex HttpDate = new(
        "^(?:Mon|Tue|Wed|Thu|Fri|Sat|Sun), [0-9]{2} (?:Jan|Feb|Mar|Apr|May|Jun|Jul|Aug|Sep|Oct|Nov|Dec) [0-9]{4} [0-9]{2}:[0-9]{2}:[0-9]{2} GMT\\z",
        RegexOptions.CultureInvariant,
        RegexTimeout
    );

    /// <summary>
    /// Parses <c>Retry-After</c> as seconds or an IMF-fixdate relative to the response's <c>Date</c> (the local clock
    /// when <c>Date</c> is missing or isn't an IMF-fixdate itself). Returns the wait in milliseconds, clamped to 0 …
    /// 365 days, or null when the header is missing or unusable.
    /// </summary>
    internal static double? ParseRetryAfter(Reply reply, DateTimeOffset now)
    {
        var value = reply.Header("Retry-After");
        if (value is null)
        {
            return null;
        }

        if (Digits.IsMatch(value))
        {
            return ClampedSeconds(value) * 1000;
        }

        var retryAt = ParseHttpDate(value);
        if (retryAt is null)
        {
            return null;
        }

        var dateHeader = reply.Header("Date");
        var date = dateHeader is null ? null : ParseHttpDate(dateHeader);
        var wait = (retryAt.Value - (date ?? now)).TotalMilliseconds;
        return Math.Min(Math.Max(0, wait), MaxRetryAfterSeconds * 1000d);
    }

    // Delta-seconds of any length, read as text so no digit string overflows, clamped to a year.
    private static long ClampedSeconds(string digits)
    {
        var significant = digits.TrimStart('0');
        return
            significant.Length <= 9
            && long.TryParse(
                significant.Length == 0 ? "0" : significant,
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out var seconds
            )
            ? Math.Min(seconds, MaxRetryAfterSeconds)
            : MaxRetryAfterSeconds;
    }

    /// <summary>
    /// Builds the response metadata from the headers; unlike the body's fields, a missing header is left out of the
    /// metadata, never zero-filled.
    /// </summary>
    internal static ResponseMeta BuildMeta(Reply reply, string? idempotencyKey, bool replayed)
    {
        var requestId = reply.RequestId;
        var rayId = reply.RayId;
        long? credits = DigitsHeader(reply, "X-AlsoAsked-Credits", MaxSafeInteger);
        var limit = DigitsHeader(reply, "X-RateLimit-Limit", MaxSafeInteger);
        var remaining = DigitsHeader(reply, "X-RateLimit-Remaining", MaxSafeInteger);
        var reset = DigitsHeader(reply, "X-RateLimit-Reset", MaxResetSeconds);
        RateLimit? rateLimit = null;
        if (limit is not null && remaining is not null && reset is not null)
        {
            rateLimit = new RateLimit
            {
                Limit = limit.Value,
                Remaining = remaining.Value,
                ResetAt = DateTimeOffset.FromUnixTimeSeconds(reset.Value),
            };
        }

        return new ResponseMeta
        {
            RequestId = requestId,
            RayId = rayId,
            Credits = credits,
            RateLimit = rateLimit,
            IdempotencyKey = idempotencyKey,
            Replayed = replayed,
        };
    }

    // A header that is not digits or is beyond the bound counts as missing, never as a clamped value.
    private static long? DigitsHeader(Reply reply, string name, long max)
    {
        var value = reply.Header(name);
        return
            value is not null
            && Digits.IsMatch(value)
            && long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed)
            && parsed <= max
            ? parsed
            : null;
    }

    // A strict IMF-fixdate: the grammar, then a date that exists and whose weekday is its own (TryParseExact checks
    // both).
    private static DateTimeOffset? ParseHttpDate(string value) =>
        HttpDate.IsMatch(value)
        && DateTimeOffset.TryParseExact(
            value,
            "r",
            CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal,
            out var parsed
        )
            ? parsed
            : null;
}
