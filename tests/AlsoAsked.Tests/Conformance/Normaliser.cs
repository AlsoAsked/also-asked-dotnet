using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Text.Json.Nodes;

namespace AlsoAsked.Tests.Conformance;

/// <summary>Turns what a call returned into the contract's normalised form.</summary>
internal static class Normaliser
{
    private static readonly string[] ErrorFields =
    [
        "type",
        "statusCode",
        "requestIds",
        "rayIds",
        "attempts",
        "idempotencyKey",
        "contentType",
        "bodyExcerpt",
        "fieldErrors",
        "page",
        "searchInputs",
        "firstSentAt",
        "retryBefore",
        "lastSearch",
        "reason",
        "allow",
        "location",
        "argument",
        "maxBodyBytes",
    ];

    /// <summary>
    /// Formats a time as RFC 3339 in UTC with <c>Z</c>, truncated to milliseconds, with a fraction only when it isn't
    /// zero and no trailing zeros (CONTRACT.md, "Normalised values").
    /// </summary>
    internal static string Rfc3339(DateTimeOffset value)
    {
        var utc = value.ToUniversalTime();
        var head = utc.ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture);
        var fraction = utc.ToString("fff", CultureInfo.InvariantCulture).TrimEnd('0');
        return fraction.Length == 0 ? head + "Z" : $"{head}.{fraction}Z";
    }

    private static JsonNode? Scalar(object? value) =>
        value switch
        {
            null => null,
            string text => JsonValue.Create(text),
            bool flag => JsonValue.Create(flag),
            int number => JsonValue.Create(number),
            long number => JsonValue.Create(number),
            double number => JsonValue.Create(number),
            DateTimeOffset time => JsonValue.Create(Rfc3339(time)),
            TimeSpan span => JsonValue.Create(span.TotalSeconds),
            _ => JsonValue.Create(value.ToString()),
        };

    private static JsonArray Array(IEnumerable<string> items)
    {
        var array = new JsonArray();
        foreach (var item in items)
        {
            array.Add(JsonValue.Create(item));
        }

        return array;
    }

    private static JsonNode? CoordinatesNode(Coordinates? value) =>
        value is null
            ? null
            : new JsonObject { ["latitude"] = value.Latitude, ["longitude"] = value.Longitude };

    internal static JsonNode? RateLimitNode(RateLimit? value) =>
        value is null
            ? null
            : new JsonObject
            {
                ["limit"] = value.Limit,
                ["remaining"] = value.Remaining,
                ["resetAt"] = Rfc3339(value.ResetAt),
            };

    internal static JsonObject Meta(ResponseMeta value) =>
        new()
        {
            ["requestId"] = value.RequestId,
            ["rayId"] = value.RayId,
            ["credits"] = value.Credits,
            ["rateLimit"] = RateLimitNode(value.RateLimit),
            ["idempotencyKey"] = value.IdempotencyKey,
            ["replayed"] = value.Replayed,
        };

    private static JsonArray Positions(IEnumerable<Result> results)
    {
        var array = new JsonArray();
        foreach (var result in results)
        {
            var position = new JsonArray();
            foreach (var part in result.Position)
            {
                position.Add(part);
            }

            array.Add(position);
        }

        return array;
    }

    private static JsonObject SearchBase(
        string id,
        string? language,
        string? region,
        Coordinates? coordinates,
        string? status,
        bool deleted,
        int? depth,
        bool? cached,
        DateTimeOffset createdAt,
        DateTimeOffset updatedAt,
        DateTimeOffset? cachedAt
    ) =>
        new()
        {
            ["id"] = id,
            ["language"] = language,
            ["region"] = region,
            ["coordinates"] = CoordinatesNode(coordinates),
            ["status"] = status,
            ["deleted"] = deleted,
            ["depth"] = depth,
            ["cached"] = cached,
            ["createdAt"] = Rfc3339(createdAt),
            ["updatedAt"] = Rfc3339(updatedAt),
            ["cachedAt"] = cachedAt is { } at ? Rfc3339(at) : null,
        };

    private static JsonObject ResultNode(Result value)
    {
        var results = new JsonArray();
        foreach (var child in value.Results)
        {
            results.Add(ResultNode(child));
        }

        var position = new JsonArray();
        foreach (var part in value.Position)
        {
            position.Add(part);
        }

        return new JsonObject
        {
            ["question"] = value.Question,
            ["position"] = position,
            ["answerExcerpt"] = value.AnswerExcerpt,
            ["answerHref"] = value.AnswerHref,
            ["answerPageTitle"] = value.AnswerPageTitle,
            ["aiOverview"] = value.AiOverview,
            ["aiOverviewHrefs"] = Array(value.AiOverviewHrefs),
            ["aiOverviewPageTitles"] = Array(value.AiOverviewPageTitles),
            ["results"] = results,
            ["resultsDepthFirst"] = Positions(value.ResultsDepthFirst()),
        };
    }

    private static JsonObject QueryNode(Query value)
    {
        var results = new JsonArray();
        foreach (var child in value.Results)
        {
            results.Add(ResultNode(child));
        }

        return new JsonObject
        {
            ["term"] = value.Term,
            ["status"] = value.Status,
            ["languageFallback"] = value.LanguageFallback,
            ["regionFallback"] = value.RegionFallback,
            ["results"] = results,
            ["isSuccess"] = value.IsSuccess,
            ["resultsDepthFirst"] = Positions(value.ResultsDepthFirst()),
        };
    }

    internal static JsonObject SearchNode(Search value)
    {
        var node = SearchBase(
            value.Id,
            value.Language,
            value.Region,
            value.Coordinates,
            value.Status,
            value.Deleted,
            value.Depth,
            value.Cached,
            value.CreatedAt,
            value.UpdatedAt,
            value.CachedAt
        );
        var queries = new JsonArray();
        foreach (var query in value.Queries)
        {
            queries.Add(QueryNode(query));
        }

        node["queries"] = queries;
        node["isComplete"] = value.IsComplete;
        node["isDeleted"] = value.IsDeleted;
        node["resultsDepthFirst"] = Positions(value.ResultsDepthFirst());
        return node;
    }

    private static JsonObject SummaryNode(SearchSummary value)
    {
        var node = SearchBase(
            value.Id,
            value.Language,
            value.Region,
            value.Coordinates,
            value.Status,
            value.Deleted,
            value.Depth,
            value.Cached,
            value.CreatedAt,
            value.UpdatedAt,
            value.CachedAt
        );
        node["terms"] = Array(value.Terms);
        node["isDeleted"] = value.IsDeleted;
        return node;
    }

    /// <summary>Dumps an SDK value into the contract's normalised shape.</summary>
    internal static JsonNode? Value(object? value)
    {
        switch (value)
        {
            case null:
                return null;
            case Search search:
                return SearchNode(search);
            case SearchSummary summary:
                return SummaryNode(summary);
            case SearchPage page:
                var results = new JsonArray();
                foreach (var summary in page.Results)
                {
                    results.Add(SummaryNode(summary));
                }

                return new JsonObject
                {
                    ["results"] = results,
                    ["total"] = page.Total,
                    ["page"] = page.Page,
                };
            case Account account:
                return new JsonObject
                {
                    ["id"] = account.Id,
                    ["name"] = account.Name,
                    ["email"] = account.Email,
                    ["planType"] = account.PlanType,
                    ["credits"] = account.Credits,
                    ["planCredits"] = account.PlanCredits,
                    ["payAsYouGoCredits"] = account.PayAsYouGoCredits,
                    ["creditsResetAt"] = Rfc3339(account.CreditsResetAt),
                    ["registeredAt"] = Rfc3339(account.RegisteredAt),
                };
            case WebhookEvent webhook:
                return new JsonObject
                {
                    ["eventId"] = webhook.EventId,
                    ["format"] = webhook.Format,
                    ["type"] = webhook.Type,
                    ["environment"] = webhook.Environment,
                    ["search"] = SearchNode(webhook.Search),
                };
            case ResponseMeta meta:
                return Meta(meta);
            case JsonNode node:
                return node.DeepClone();
            case IReadOnlyDictionary<string, IReadOnlyList<string>> headers:
                var dump = new JsonObject();
                foreach (var (name, values) in headers)
                {
                    dump[name] = values.Count == 1 ? JsonValue.Create(values[0]) : Array(values);
                }

                return dump;
            case string or bool or int or long or double or DateTimeOffset or TimeSpan:
                return Scalar(value);
            case IEnumerable items:
                var list = new JsonArray();
                foreach (var item in items)
                {
                    list.Add(Value(item));
                }

                return list;
            default:
                return JsonValue.Create(value.ToString());
        }
    }

    /// <summary>Names the contract's error class of an exception: <c>FooException</c> is <c>FooError</c>.</summary>
    internal static string ErrorClass(object? error)
    {
        var name = error?.GetType().Name ?? "null";
        return error is AlsoAskedException && name.EndsWith("Exception", StringComparison.Ordinal)
            ? name.Substring(0, name.Length - "Exception".Length) + "Error"
            : name;
    }

    private static PropertyInfo? Property(Exception error, string field)
    {
        var name =
            field == "type" ? "ErrorType" : char.ToUpperInvariant(field[0]) + field.Substring(1);
        return error.GetType().GetProperty(name, BindingFlags.Public | BindingFlags.Instance);
    }

    private static JsonNode? ErrorField(string field, object? value) =>
        field switch
        {
            "requestIds" or "rayIds" => Array((IEnumerable<string>)value!),
            "firstSentAt" or "retryBefore" => Scalar(value),
            "lastSearch" => value is Search search ? SearchNode(search) : null,
            "fieldErrors" => FieldErrors((IEnumerable<FieldError>)value!),
            "searchInputs" => SearchInputsNode((SearchInputs)value!),
            _ => Scalar(value),
        };

    private static JsonArray FieldErrors(IEnumerable<FieldError> items)
    {
        var array = new JsonArray();
        foreach (var item in items)
        {
            array.Add(new JsonObject { ["field"] = item.Field, ["message"] = item.Message });
        }

        return array;
    }

    private static JsonObject SearchInputsNode(SearchInputs value)
    {
        var node = new JsonObject { ["terms"] = Array(value.Terms) };
        var options = value.Options;
        if (options.Language is not null)
        {
            node["language"] = options.Language;
        }

        if (options.Region is not null)
        {
            node["region"] = options.Region;
        }

        if (options.Depth is { } depth)
        {
            node["depth"] = depth;
        }

        if (options.Fresh is { } fresh)
        {
            node["fresh"] = fresh;
        }

        if (options.NotifyWebhooks is { } notify)
        {
            node["notifyWebhooks"] = notify;
        }

        if (options.Coordinates is not null)
        {
            node["coordinates"] = CoordinatesNode(options.Coordinates);
        }

        return node;
    }

    /// <summary>Dumps an error's fields in the normalised shape.</summary>
    internal static JsonObject Error(Exception error)
    {
        var known = error as AlsoAskedException;
        var output = new JsonObject
        {
            ["class"] = ErrorClass(error),
            ["message"] = error.Message,
            ["retryable"] = known?.Retryable,
            ["requestId"] = known?.RequestId,
            ["rayId"] = known?.RayId,
            ["credits"] = known?.Credits,
            ["rateLimit"] = RateLimitNode(known?.RateLimit),
            ["retryAfter"] = known?.RetryAfter?.TotalSeconds,
            ["searchId"] = known?.SearchId,
        };
        foreach (var field in ErrorFields)
        {
            if (Property(error, field) is { } property)
            {
                output[field] = ErrorField(field, property.GetValue(error));
            }
        }

        if (output["class"].Str() == "IdempotencyKeyMismatchError" && output["fieldErrors"] is null)
        {
            output["fieldErrors"] = new JsonArray();
        }

        return output;
    }
}
