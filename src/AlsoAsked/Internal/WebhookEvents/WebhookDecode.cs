using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using AlsoAsked.Internal.Decoding;

namespace AlsoAsked.Internal.WebhookEvents;

/// <summary>Decodes a verified webhook body into a <see cref="WebhookEvent"/>.</summary>
internal static class WebhookDecode
{
    /// <summary>Decodes the body; a v1 body (no <c>event_id</c>) is normalised best-effort first.</summary>
    internal static WebhookEvent Decode(byte[] raw)
    {
        JsonObject body;
        try
        {
            body =
                JsonNode.Parse(raw) as JsonObject
                ?? throw new DecodeException("The body is not a JSON object.");
        }
        catch (Exception error)
            when (error is JsonException or ArgumentException or InvalidOperationException)
        {
            throw new DecodeException("The body is not JSON.", error);
        }

        var isV1 = !body.ContainsKey("event_id");
        if (isV1)
        {
            body = NormaliseV1(body);
        }

        SearchDto dto;
        try
        {
            dto = body.Deserialize(WireContext.Default.SearchDto)
                ?? throw new DecodeException("The body is not a JSON object.");
        }
        catch (JsonException error)
        {
            throw new DecodeException("The body doesn't decode.", error);
        }

        return new WebhookEvent
        {
            EventId = isV1 ? null : AsText(body["event_id"]),
            Format = isV1 ? WebhookFormat.V1 : WebhookFormat.V11,
            Type = isV1 ? null : AsText(body["event_type"]),
            Environment = isV1 ? null : AsText(body["environment"]),
            Search = Mapper.ToSearch(dto, null),
        };
    }

    private static string? AsText(JsonNode? node) =>
        node is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

    private static string Canonical(JsonNode? node)
    {
        switch (node)
        {
            case JsonArray array:
                return "[" + string.Join(",", array.Select(Canonical)) + "]";
            case JsonObject obj:
                return "{"
                    + string.Join(
                        ",",
                        obj.OrderBy(pair => pair.Key, StringComparer.Ordinal)
                            .Select(pair =>
                                JsonValue.Create(pair.Key)!.ToJsonString()
                                + ":"
                                + Canonical(pair.Value)
                            )
                    )
                    + "}";
            default:
                return node is null ? "null" : node.ToJsonString();
        }
    }

    private static List<JsonObject> ChildObjects(JsonObject result) =>
        result["results"] is JsonArray array ? array.OfType<JsonObject>().ToList() : [];

    private static IEnumerable<JsonObject> Descendants(JsonObject result)
    {
        foreach (var child in ChildObjects(result))
        {
            yield return child;
            foreach (var deeper in Descendants(child))
            {
                yield return deeper;
            }
        }
    }

    private static JsonObject Clone(JsonObject source)
    {
        var copy = new JsonObject();
        foreach (var pair in source)
        {
            copy[pair.Key] = pair.Value?.DeepClone();
        }

        return copy;
    }

    private static JsonObject WithPositions(JsonObject result, List<int> position)
    {
        var copy = Clone(result);
        var children = new JsonArray();
        var index = 0;
        foreach (var child in ChildObjects(result))
        {
            index++;
            children.Add((JsonNode?)WithPositions(child, [.. position, index]));
        }

        copy["position"] = new JsonArray(
            position.Select(value => (JsonNode)JsonValue.Create(value)).ToArray()
        );
        copy["results"] = children;
        return copy;
    }

    private static List<JsonObject> CheckedResults(JsonNode? value, string where)
    {
        if (value is null)
        {
            return [];
        }

        if (value is not JsonArray array)
        {
            throw new DecodeException($"{where} is not a list");
        }

        var results = new List<JsonObject>();
        for (var index = 0; index < array.Count; index++)
        {
            if (array[index] is not JsonObject item)
            {
                throw new DecodeException($"{where}[{index}] is not an object");
            }

            CheckedResults(item["results"], $"{where}[{index}].results");
            results.Add(item);
        }

        return results;
    }

    private static List<JsonObject> V1Roots(List<JsonObject> results)
    {
        var nested = new HashSet<string>(
            results.SelectMany(Descendants).Select(Canonical),
            StringComparer.Ordinal
        );
        var roots = new List<JsonObject>();
        var index = 0;
        foreach (var result in results.Where(result => !nested.Contains(Canonical(result))))
        {
            index++;
            roots.Add(WithPositions(result, [index]));
        }

        return roots;
    }

    private static JsonObject NormaliseV1(JsonObject body)
    {
        var queries = body["queries"];
        if (queries is not null && queries is not JsonArray)
        {
            throw new DecodeException("queries is not a list");
        }

        var normalised = new List<JsonObject>();
        var array = queries as JsonArray ?? [];
        for (var index = 0; index < array.Count; index++)
        {
            if (array[index] is not JsonObject query)
            {
                throw new DecodeException($"queries[{index}] is not an object");
            }

            var roots = V1Roots(CheckedResults(query["results"], $"queries[{index}].results"));
            var copy = Clone(query);
            copy["status"] = roots.Count > 0 ? "success" : null;
            copy["results"] = new JsonArray(roots.Select(root => (JsonNode)root).ToArray());
            normalised.Add(copy);
        }

        var wholeSuccess =
            AsText(body["status"]) == "success"
            && normalised.Count > 0
            && normalised.All(query => AsText(query["status"]) == "success");
        JsonNode? decoded = new JsonArray();
        if (wholeSuccess)
        {
            decoded = new JsonArray(normalised.Select(query => (JsonNode)query).ToArray());
        }
        else if (queries is null)
        {
            decoded = null;
        }

        var result = Clone(body);
        result["queries"] = decoded;
        return result;
    }
}
