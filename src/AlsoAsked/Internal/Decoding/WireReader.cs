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
        && value.TryGetInt32(out var parsed)
            ? parsed
            : null;

    private static long? Int64(JsonElement parent, string name) =>
        Property(parent, name, out var value)
        && value.ValueKind == JsonValueKind.Number
        && value.TryGetInt64(out var parsed)
            ? parsed
            : null;

    private static double? Number(JsonElement parent, string name)
    {
        if (!Property(parent, name, out var value) || value.ValueKind != JsonValueKind.Number)
        {
            return null;
        }

        return
            value.TryGetDouble(out var parsed)
            && !double.IsNaN(parsed)
            && !double.IsInfinity(parsed)
            ? parsed
            : null;
    }

    private static DateTimeOffset? Timestamp(JsonElement parent, string name) =>
        Property(parent, name, out var value) && value.ValueKind == JsonValueKind.String
            ? ParseTimestamp(value.GetString()!)
            : null;

    private static readonly string[] TimestampFormats =
    [
        "yyyy-MM-dd'T'HH:mm:sszzz",
        "yyyy-MM-dd'T'HH:mm:ss.FFFFFFFzzz",
        "yyyy-MM-dd'T'HH:mm:ss'Z'",
        "yyyy-MM-dd'T'HH:mm:ss.FFFFFFF'Z'",
    ];

    private static DateTimeOffset? ParseTimestamp(string text) =>
        DateTimeOffset.TryParseExact(
            text,
            TimestampFormats,
            CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
            out var parsed
        )
            ? parsed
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
                item.ValueKind == JsonValueKind.Number && item.TryGetInt32(out var parsed)
                    ? parsed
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
}
