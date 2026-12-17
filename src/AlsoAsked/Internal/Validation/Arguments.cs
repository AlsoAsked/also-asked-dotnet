using System;
using System.Collections.Generic;

namespace AlsoAsked.Internal.Validation;

/// <summary>The local checks of the call arguments: only what would build a malformed request.</summary>
internal static class Arguments
{
    internal static InvalidArgumentException Invalid(string argument, string message) =>
        new(message, argument);

    /// <summary>Checks a search ID: a non-empty run of ASCII letters and digits.</summary>
    internal static string SearchId(string? searchId)
    {
        if (string.IsNullOrEmpty(searchId))
        {
            throw Invalid(
                nameof(searchId),
                "searchId must be a non-empty run of ASCII letters and digits."
            );
        }

        foreach (var character in searchId!)
        {
            if (!(character is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '0' and <= '9'))
            {
                throw Invalid(
                    nameof(searchId),
                    "searchId must be a non-empty run of ASCII letters and digits."
                );
            }
        }

        return searchId;
    }

    /// <summary>Checks an idempotency key: 1 to 255 visible ASCII characters, none of space, quote, comma or backslash.</summary>
    internal static string IdempotencyKey(string? key)
    {
        const string message =
            "IdempotencyKey must be 1 to 255 visible ASCII characters, with no space, double quote, comma, backslash, CR or LF.";
        if (key is null || key.Length is 0 or > 255)
        {
            throw Invalid("IdempotencyKey", message);
        }

        foreach (var character in key)
        {
            if (character is < '!' or > '~' or '"' or ',' or '\\')
            {
                throw Invalid("IdempotencyKey", message);
            }
        }

        return key;
    }

    /// <summary>Checks the terms: a non-empty list of strings, none with an unpaired surrogate (it would be sent as U+FFFD).</summary>
    internal static IReadOnlyList<string> Terms(IReadOnlyList<string>? terms)
    {
        if (terms is null || terms.Count == 0)
        {
            throw Invalid(nameof(terms), "terms must be a non-empty list of strings.");
        }

        var copy = new List<string>(terms.Count);
        foreach (var term in terms)
        {
            if (term is null)
            {
                throw Invalid(nameof(terms), "terms must be a non-empty list of strings.");
            }

            if (HasUnpairedSurrogate(term))
            {
                throw Invalid(
                    nameof(terms),
                    "A term has an unpaired UTF-16 surrogate, which can't be sent as it is."
                );
            }

            copy.Add(term);
        }

        return copy.AsReadOnly();
    }

    private static bool HasUnpairedSurrogate(string text)
    {
        for (var index = 0; index < text.Length; index++)
        {
            if (
                char.IsHighSurrogate(text[index])
                && index + 1 < text.Length
                && char.IsLowSurrogate(text[index + 1])
            )
            {
                index++;
            }
            else if (char.IsSurrogate(text[index]))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Checks coordinates: a pair of finite numbers.</summary>
    internal static Coordinates? Coordinates(Coordinates? coordinates)
    {
        if (coordinates is null)
        {
            return null;
        }

        if (!IsFinite(coordinates.Latitude) || !IsFinite(coordinates.Longitude))
        {
            throw Invalid("Coordinates", "Coordinates must hold two finite numbers.");
        }

        return coordinates;
    }

    private static bool IsFinite(double value) => !double.IsNaN(value) && !double.IsInfinity(value);

    /// <summary>Checks a wait timeout: zero or more.</summary>
    internal static double? WaitTimeout(TimeSpan? waitTimeout)
    {
        if (waitTimeout is null)
        {
            return null;
        }

        if (waitTimeout.Value < TimeSpan.Zero)
        {
            throw Invalid(nameof(RequestOptions.WaitTimeout), "WaitTimeout must be zero or more.");
        }

        return waitTimeout.Value.TotalMilliseconds;
    }

    /// <summary>Checks a per-call request timeout: above zero.</summary>
    internal static double? RequestTimeout(TimeSpan? requestTimeout)
    {
        if (requestTimeout is null)
        {
            return null;
        }

        if (requestTimeout.Value <= TimeSpan.Zero)
        {
            throw Invalid(
                nameof(RequestOptions.RequestTimeout),
                "RequestTimeout must be above zero."
            );
        }

        return requestTimeout.Value.TotalMilliseconds;
    }

    /// <summary>Checks a per-call retry count: zero or more.</summary>
    internal static int? MaxRetries(int? maxRetries)
    {
        if (maxRetries is null)
        {
            return null;
        }

        if (maxRetries.Value < 0)
        {
            throw Invalid(nameof(RequestOptions.MaxRetries), "MaxRetries must be zero or more.");
        }

        return maxRetries;
    }

    /// <summary>Checks a per-call maximum rate-limit wait: zero or more.</summary>
    internal static double? MaxRetryWait(TimeSpan? maxRetryWait)
    {
        if (maxRetryWait is null)
        {
            return null;
        }

        if (maxRetryWait.Value < TimeSpan.Zero)
        {
            throw Invalid(
                nameof(RequestOptions.MaxRetryWait),
                "MaxRetryWait must be zero or more."
            );
        }

        return maxRetryWait.Value.TotalMilliseconds;
    }
}
