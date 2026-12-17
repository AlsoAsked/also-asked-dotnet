using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Text.Json;

namespace AlsoAsked.Internal.Decoding;

/// <summary>A body that doesn't decode into the model it should.</summary>
internal sealed class DecodeException : Exception
{
    internal DecodeException(string message, Exception? inner = null)
        : base(message, inner) { }
}

/// <summary>
/// Reads the wire shapes leniently and builds the public models: a field of the wrong type, a fractional or
/// out-of-range number in an integer field, or a non-finite number in a numeric field decodes like a missing field
/// (CONTRACT.md, "Responses" and "Decoding"). An <c>id</c> of the wrong type decodes as missing, so the required-id
/// check still fails it.
/// </summary>
internal static class WireReader
{
    private static readonly DateTimeOffset Epoch = new(1970, 1, 1, 0, 0, 0, TimeSpan.Zero);

    internal static Account DecodeAccount(byte[] body, ResponseMeta meta)
    {
        using var document = ParseObject(body);
        var root = document.RootElement;
        return new Account
        {
            Id = RequireId(Text(root, "id")),
            Name = Text(root, "name") ?? string.Empty,
            Email = Text(root, "email") ?? string.Empty,
            PlanType = Text(root, "plan_type") ?? string.Empty,
            Credits = Int64(root, "credits") ?? 0,
            PlanCredits = Int64(root, "web_credits") ?? 0,
            PayAsYouGoCredits = Int64(root, "api_credits") ?? 0,
            CreditsResetAt = Timestamp(root, "credits_reset_at") ?? Epoch,
            RegisteredAt = Timestamp(root, "registered_at") ?? Epoch,
            Meta = meta,
        };
    }

    internal static SearchPage DecodePage(byte[] body, ResponseMeta meta)
    {
        using var document = ParseObject(body);
        var root = document.RootElement;
        var results = new List<SearchSummary>();
        if (Property(root, "results", out var value) && value.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in value.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object)
                {
                    throw new DecodeException("The body has no id.");
                }

                results.Add(DecodeSummary(item));
            }
        }

        return new SearchPage
        {
            Results = results.AsReadOnly(),
            Total = Int64(root, "total") ?? 0,
            Page = Int64(root, "page") ?? 0,
            Meta = meta,
        };
    }

    internal static Search DecodeSearch(byte[] body, ResponseMeta? meta)
    {
        using var document = ParseObject(body);
        return DecodeSearch(document.RootElement, meta);
    }

    internal static Search DecodeSearch(JsonElement root, ResponseMeta? meta)
    {
        var queries = new List<Query>();
        var queriesPresent =
            Property(root, "queries", out var value) && value.ValueKind == JsonValueKind.Array;
        if (queriesPresent)
        {
            foreach (var item in value.EnumerateArray())
            {
                queries.Add(
                    item.ValueKind == JsonValueKind.Object ? DecodeQuery(item) : new Query()
                );
            }
        }

        return new Search
        {
            Id = RequireId(Text(root, "id")),
            Language = Text(root, "language"),
            Region = Text(root, "region"),
            Coordinates = ToCoordinates(Number(root, "latitude"), Number(root, "longitude")),
            Status = Text(root, "status"),
            Deleted = Bool(root, "deleted") ?? false,
            Depth = Int32(root, "depth"),
            Cached = Bool(root, "cached"),
            CreatedAt = Timestamp(root, "created_at") ?? Epoch,
            UpdatedAt = Timestamp(root, "updated_at") ?? Epoch,
            CachedAt = Timestamp(root, "cached_at"),
            Queries = queries.AsReadOnly(),
            QueriesPresent = queriesPresent,
            Meta = meta,
        };
    }

    /// <summary>Parses a response body as a JSON object and rejects repeated properties.</summary>
    internal static JsonDocument ParseObject(byte[] body)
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

    private static ReadOnlyCollection<string> Strings(JsonElement parent, string name)
    {
        var strings = new List<string>();
        if (Property(parent, name, out var value) && value.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in value.EnumerateArray())
            {
                strings.Add(
                    item.ValueKind == JsonValueKind.String
                        ? item.GetString() ?? string.Empty
                        : string.Empty
                );
            }
        }

        return strings.AsReadOnly();
    }

    private static ReadOnlyCollection<int> Positions(JsonElement parent, string name)
    {
        var positions = new List<int>();
        if (Property(parent, name, out var value) && value.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in value.EnumerateArray())
            {
                positions.Add(
                    item.ValueKind == JsonValueKind.Number && item.TryGetInt32(out var parsed)
                        ? parsed
                        : 0
                );
            }
        }

        return positions.AsReadOnly();
    }

    private static SearchSummary DecodeSummary(JsonElement root)
    {
        var terms = new List<string>();
        if (Property(root, "terms", out var value) && value.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in value.EnumerateArray())
            {
                terms.Add(
                    item.ValueKind == JsonValueKind.String
                        ? item.GetString() ?? string.Empty
                        : string.Empty
                );
            }
        }

        return new SearchSummary
        {
            Id = RequireId(Text(root, "id")),
            Language = Text(root, "language"),
            Region = Text(root, "region"),
            Coordinates = ToCoordinates(Number(root, "latitude"), Number(root, "longitude")),
            Status = Text(root, "status"),
            Deleted = Bool(root, "deleted") ?? false,
            Depth = Int32(root, "depth"),
            Cached = Bool(root, "cached"),
            CreatedAt = Timestamp(root, "created_at") ?? Epoch,
            UpdatedAt = Timestamp(root, "updated_at") ?? Epoch,
            CachedAt = Timestamp(root, "cached_at"),
            Terms = terms.AsReadOnly(),
        };
    }

    private static Query DecodeQuery(JsonElement root) =>
        new()
        {
            Term = Text(root, "term") ?? string.Empty,
            Status = Text(root, "status") ?? string.Empty,
            LanguageFallback = Bool(root, "language_fallback"),
            RegionFallback = Bool(root, "region_fallback"),
            Results = DecodeResults(root, "results"),
        };

    private static Result DecodeResult(JsonElement root) =>
        new()
        {
            Question = Text(root, "question") ?? string.Empty,
            Position = Positions(root, "position"),
            AnswerExcerpt = Text(root, "answer_excerpt"),
            AnswerHref = Text(root, "answer_href"),
            AnswerPageTitle = Text(root, "answer_page_title"),
            AiOverview = Bool(root, "ai_overview") ?? false,
            AiOverviewHrefs = Strings(root, "ai_overview_hrefs"),
            AiOverviewPageTitles = Strings(root, "ai_overview_page_titles"),
            Results = DecodeResults(root, "results"),
        };

    private static ReadOnlyCollection<Result> DecodeResults(JsonElement parent, string name)
    {
        var results = new List<Result>();
        if (Property(parent, name, out var value) && value.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in value.EnumerateArray())
            {
                results.Add(
                    item.ValueKind == JsonValueKind.Object ? DecodeResult(item) : new Result()
                );
            }
        }

        return results.AsReadOnly();
    }

    private static Coordinates? ToCoordinates(double? latitude, double? longitude) =>
        latitude is { } lat && longitude is { } lon ? new Coordinates(lat, lon) : null;

    private static string RequireId(string? id) =>
        id ?? throw new DecodeException("The body has no id.");
}
