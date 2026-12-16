using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json;

namespace AlsoAsked.Internal.Decoding;

/// <summary>
/// Reads the wire shapes leniently: a field of the wrong type, a fractional or out-of-range number in an integer
/// field, or a non-finite number in a numeric field decodes like a missing field (CONTRACT.md, "Responses" and
/// "Decoding"). An <c>id</c> of the wrong type decodes as missing, so the mapper's required-id check still fails it.
/// </summary>
internal static class WireReader
{
    internal static AccountDto ReadAccount(byte[] body)
    {
        using var document = Parse(body);
        var root = document.RootElement;
        return new AccountDto
        {
            Id = Text(root, "id"),
            Name = Text(root, "name"),
            Email = Text(root, "email"),
            PlanType = Text(root, "plan_type"),
            Credits = Int64(root, "credits"),
            WebCredits = Int64(root, "web_credits"),
            ApiCredits = Int64(root, "api_credits"),
            CreditsResetAt = Timestamp(root, "credits_reset_at"),
            RegisteredAt = Timestamp(root, "registered_at"),
        };
    }

    internal static SearchPageDto ReadPage(byte[] body)
    {
        using var document = Parse(body);
        var root = document.RootElement;
        return new SearchPageDto
        {
            Results = Summaries(root, "results"),
            Total = Int64(root, "total"),
            Page = Int64(root, "page"),
        };
    }

    internal static SearchDto ReadSearch(byte[] body)
    {
        using var document = Parse(body);
        return ReadSearch(document.RootElement);
    }

    private static SearchDto ReadSearch(JsonElement root) =>
        new()
        {
            Id = Text(root, "id"),
            Language = Text(root, "language"),
            Region = Text(root, "region"),
            Latitude = Number(root, "latitude"),
            Longitude = Number(root, "longitude"),
            Status = Text(root, "status"),
            Deleted = Bool(root, "deleted"),
            Depth = Int32(root, "depth"),
            Cached = Bool(root, "cached"),
            CreatedAt = Timestamp(root, "created_at"),
            UpdatedAt = Timestamp(root, "updated_at"),
            CachedAt = Timestamp(root, "cached_at"),
            Queries = Queries(root, "queries"),
        };

    private static SearchSummaryDto ReadSummary(JsonElement root) =>
        new()
        {
            Id = Text(root, "id"),
            Language = Text(root, "language"),
            Region = Text(root, "region"),
            Latitude = Number(root, "latitude"),
            Longitude = Number(root, "longitude"),
            Status = Text(root, "status"),
            Deleted = Bool(root, "deleted"),
            Depth = Int32(root, "depth"),
            Cached = Bool(root, "cached"),
            CreatedAt = Timestamp(root, "created_at"),
            UpdatedAt = Timestamp(root, "updated_at"),
            CachedAt = Timestamp(root, "cached_at"),
            Terms = Strings(root, "terms"),
        };

    private static QueryDto ReadQuery(JsonElement root) =>
        new()
        {
            Term = Text(root, "term"),
            Status = Text(root, "status"),
            LanguageFallback = Bool(root, "language_fallback"),
            RegionFallback = Bool(root, "region_fallback"),
            Results = Results(root, "results"),
        };

    private static ResultDto ReadResult(JsonElement root) =>
        new()
        {
            Question = Text(root, "question"),
            Position = Positions(root, "position"),
            AnswerExcerpt = Text(root, "answer_excerpt"),
            AnswerHref = Text(root, "answer_href"),
            AnswerPageTitle = Text(root, "answer_page_title"),
            AiOverview = Bool(root, "ai_overview"),
            AiOverviewHrefs = Strings(root, "ai_overview_hrefs"),
            AiOverviewPageTitles = Strings(root, "ai_overview_page_titles"),
            Results = Results(root, "results"),
        };

    private static JsonDocument Parse(byte[] body)
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(body);
        }
        catch (JsonException)
        {
            throw new DecodeException("The body doesn't decode.");
        }

        try
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                throw new DecodeException("The body is not a JSON object.");
            }

            RejectDuplicateProperties(root);
            return document;
        }
        catch
        {
            document.Dispose();
            throw;
        }
    }

    // Keeps this SDK's decoder choice: a repeated property name anywhere in the body doesn't decode.
    private static void RejectDuplicateProperties(JsonElement element)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                var names = new HashSet<string>(StringComparer.Ordinal);
                foreach (var property in element.EnumerateObject())
                {
                    if (!names.Add(property.Name))
                    {
                        throw new DecodeException("The body repeats a property.");
                    }

                    RejectDuplicateProperties(property.Value);
                }

                break;
            case JsonValueKind.Array:
                foreach (var item in element.EnumerateArray())
                {
                    RejectDuplicateProperties(item);
                }

                break;
            default:
                break;
        }
    }

    private static bool Property(JsonElement parent, string name, out JsonElement value) =>
        parent.TryGetProperty(name, out value) && value.ValueKind != JsonValueKind.Null;

    private static string? Text(JsonElement parent, string name) =>
        Property(parent, name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static bool? Bool(JsonElement parent, string name)
    {
        if (!Property(parent, name, out var value))
        {
            return null;
        }

        return value.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            _ => null,
        };
    }

    private static int? Int32(JsonElement parent, string name) =>
        Property(parent, name, out var value)
        && value.ValueKind == JsonValueKind.Number
        && TryInteger(value.GetRawText(), int.MinValue, int.MaxValue, out var parsed)
            ? (int)parsed
            : null;

    private static long? Int64(JsonElement parent, string name) =>
        Property(parent, name, out var value)
        && value.ValueKind == JsonValueKind.Number
        && TryInteger(value.GetRawText(), long.MinValue, long.MaxValue, out var parsed)
            ? parsed
            : null;

    private static double? Number(JsonElement parent, string name)
    {
        if (!Property(parent, name, out var value) || value.ValueKind != JsonValueKind.Number)
        {
            return null;
        }

        return
            double.TryParse(
                value.GetRawText(),
                NumberStyles.Float,
                CultureInfo.InvariantCulture,
                out var parsed
            )
            && !double.IsNaN(parsed)
            && !double.IsInfinity(parsed)
            ? parsed
            : null;
    }

    private static DateTimeOffset? Timestamp(JsonElement parent, string name) =>
        Property(parent, name, out var value) && value.ValueKind == JsonValueKind.String
            ? UtcTimestampConverter.Parse(value.GetString()!)
            : null;

    private static List<string?>? Strings(JsonElement parent, string name)
    {
        if (!Property(parent, name, out var value) || value.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        var strings = new List<string?>();
        foreach (var item in value.EnumerateArray())
        {
            strings.Add(item.ValueKind == JsonValueKind.String ? item.GetString() : null);
        }

        return strings;
    }

    private static List<int>? Positions(JsonElement parent, string name)
    {
        if (!Property(parent, name, out var value) || value.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        var positions = new List<int>();
        foreach (var item in value.EnumerateArray())
        {
            positions.Add(
                item.ValueKind == JsonValueKind.Number
                && TryInteger(item.GetRawText(), int.MinValue, int.MaxValue, out var parsed)
                    ? (int)parsed
                    : 0
            );
        }

        return positions;
    }

    private static List<SearchSummaryDto?>? Summaries(JsonElement parent, string name)
    {
        if (!Property(parent, name, out var value) || value.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        var summaries = new List<SearchSummaryDto?>();
        foreach (var item in value.EnumerateArray())
        {
            summaries.Add(
                item.ValueKind == JsonValueKind.Object ? ReadSummary(item) : new SearchSummaryDto()
            );
        }

        return summaries;
    }

    private static List<QueryDto?>? Queries(JsonElement parent, string name)
    {
        if (!Property(parent, name, out var value) || value.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        var queries = new List<QueryDto?>();
        foreach (var item in value.EnumerateArray())
        {
            queries.Add(item.ValueKind == JsonValueKind.Object ? ReadQuery(item) : new QueryDto());
        }

        return queries;
    }

    private static List<ResultDto?>? Results(JsonElement parent, string name)
    {
        if (!Property(parent, name, out var value) || value.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        var results = new List<ResultDto?>();
        foreach (var item in value.EnumerateArray())
        {
            results.Add(
                item.ValueKind == JsonValueKind.Object ? ReadResult(item) : new ResultDto()
            );
        }

        return results;
    }

    /// <summary>
    /// Reads a JSON number that holds an integer, 52 and 52.0 and 1.1e2 alike, exactly, without floating-point
    /// rounding, and returns false when it is fractional or outside the given range. The token must be a JSON
    /// number.
    /// </summary>
    internal static bool TryInteger(string token, long min, long max, out long value)
    {
        value = 0;
        if (
            !SplitNumber(
                token,
                out var digits,
                out var fractionLength,
                out var exponent,
                out var negative
            )
        )
        {
            return false;
        }

        var firstSignificant = 0;
        while (firstSignificant < digits.Length && digits[firstSignificant] == '0')
        {
            firstSignificant++;
        }

        if (firstSignificant == digits.Length)
        {
            return min <= 0 && max >= 0;
        }

        var significantLength = digits.Length - firstSignificant;
        var scale = exponent - fractionLength;
        return scale < 0
            ? TryNegativeScale(
                digits,
                firstSignificant,
                significantLength,
                (int)(-scale),
                negative,
                min,
                max,
                out value
            )
            : TryPositiveScale(
                digits,
                firstSignificant,
                significantLength,
                scale,
                negative,
                min,
                max,
                out value
            );
    }

    private static bool SplitNumber(
        string token,
        out char[] digits,
        out int fractionLength,
        out long exponent,
        out bool negative
    )
    {
        digits = [];
        fractionLength = 0;
        exponent = 0;
        negative = token.Length > 0 && token[0] == '-';
        var index = negative ? 1 : 0;
        var integerStart = index;
        while (index < token.Length && IsDigit(token[index]))
        {
            index++;
        }

        var integerLength = index - integerStart;
        if (integerLength == 0)
        {
            return false;
        }

        var fractionStart = 0;
        if (index < token.Length && token[index] == '.')
        {
            index++;
            fractionStart = index;
            while (index < token.Length && IsDigit(token[index]))
            {
                index++;
            }

            fractionLength = index - fractionStart;
        }

        if (!TryExponent(token, ref index, out exponent) || index != token.Length)
        {
            return false;
        }

        digits = new char[integerLength + fractionLength];
        token.CopyTo(integerStart, digits, 0, integerLength);
        if (fractionLength > 0)
        {
            token.CopyTo(fractionStart, digits, integerLength, fractionLength);
        }

        return true;
    }

    private static bool TryExponent(string token, ref int index, out long exponent)
    {
        exponent = 0;
        if (index >= token.Length || (token[index] != 'e' && token[index] != 'E'))
        {
            return true;
        }

        index++;
        var exponentNegative = false;
        if (index < token.Length && (token[index] == '+' || token[index] == '-'))
        {
            exponentNegative = token[index] == '-';
            index++;
        }

        var start = index;
        while (index < token.Length && IsDigit(token[index]))
        {
            index++;
        }

        var length = index - start;
        if (length == 0)
        {
            return false;
        }

        if (length > 9)
        {
            exponent = exponentNegative ? -1_000_000_000L : 1_000_000_000L;
            return true;
        }

#if NET6_0_OR_GREATER
        exponent = long.Parse(
            token.AsSpan(start, length),
            NumberStyles.None,
            CultureInfo.InvariantCulture
        );
#else
        exponent = long.Parse(
            token.Substring(start, length),
            NumberStyles.None,
            CultureInfo.InvariantCulture
        );
#endif
        if (exponentNegative)
        {
            exponent = -exponent;
        }

        return true;
    }

    private static bool TryNegativeScale(
        char[] digits,
        int firstSignificant,
        int significantLength,
        int drop,
        bool negative,
        long min,
        long max,
        out long value
    )
    {
        value = 0;
        if (drop > significantLength)
        {
            return false;
        }

        var cut = digits.Length - drop;
        for (var position = cut; position < digits.Length; position++)
        {
            if (digits[position] != '0')
            {
                return false;
            }
        }

        significantLength -= drop;
        return ParseDigits(
            digits,
            firstSignificant,
            significantLength,
            negative,
            min,
            max,
            out value
        );
    }

    private static bool TryPositiveScale(
        char[] digits,
        int firstSignificant,
        int significantLength,
        long scale,
        bool negative,
        long min,
        long max,
        out long value
    )
    {
        value = 0;
        if (scale > 19 - significantLength)
        {
            return false;
        }

        var padded = new char[significantLength + (int)scale];
        Array.Copy(digits, firstSignificant, padded, 0, significantLength);
        for (var position = significantLength; position < padded.Length; position++)
        {
            padded[position] = '0';
        }

        return ParseDigits(padded, 0, padded.Length, negative, min, max, out value);
    }

    private static bool ParseDigits(
        char[] digits,
        int offset,
        int length,
        bool negative,
        long min,
        long max,
        out long value
    )
    {
        value = 0;
        var chars = new char[length + (negative ? 1 : 0)];
        var position = 0;
        if (negative)
        {
            chars[position++] = '-';
        }

        Array.Copy(digits, offset, chars, position, length);
        if (
            !long.TryParse(
                new string(chars),
                NumberStyles.AllowLeadingSign,
                CultureInfo.InvariantCulture,
                out var parsed
            )
            || parsed < min
            || parsed > max
        )
        {
            return false;
        }

        value = parsed;
        return true;
    }

    private static bool IsDigit(char character) => character is >= '0' and <= '9';
}
