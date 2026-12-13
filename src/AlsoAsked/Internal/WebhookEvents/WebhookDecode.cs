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
    internal static WebhookEvent Decode(ReadOnlySpan<byte> raw)
    {
        var envelope = Scan(raw);
        if (!envelope.HasEventId)
        {
            return DecodeV1(raw);
        }

        SearchDto dto;
        try
        {
            dto = JsonSerializer.Deserialize(raw, WireContext.Default.SearchDto)
                ?? throw new DecodeException("The body is not a JSON object.");
        }
        catch (JsonException error)
        {
            throw new DecodeException("The body doesn't decode.", error);
        }

        return new WebhookEvent
        {
            EventId = envelope.EventId,
            Format = WebhookFormat.V11,
            Type = envelope.EventType,
            Environment = envelope.Environment,
            Search = Mapper.ToSearch(dto, null),
        };
    }

    // Scan has shown the body is a JSON object with no repeated top-level property; a repeated one deeper down makes
    // the tree throw ArgumentException, which is as undecodable as it is in a v1.1 body.
    private static WebhookEvent DecodeV1(ReadOnlySpan<byte> raw)
    {
        SearchDto dto;
        try
        {
            var body = (JsonObject)JsonNode.Parse(raw)!;
            dto = NormaliseV1(body).Deserialize(WireContext.Default.SearchDto)!;
        }
        catch (Exception error)
            when (error is JsonException or ArgumentException or InvalidOperationException)
        {
            throw new DecodeException("The body doesn't decode.", error);
        }

        return new WebhookEvent
        {
            EventId = null,
            Format = WebhookFormat.V1,
            Type = null,
            Environment = null,
            Search = Mapper.ToSearch(dto, null),
        };
    }

    // Reads the whole body once, without building a tree: it must be a JSON object, and the three envelope fields
    // of a v1.1 event sit at its top level.
    private static Envelope Scan(ReadOnlySpan<byte> raw)
    {
        var hasEventId = false;
        string? eventId = null;
        string? eventType = null;
        string? environment = null;
        try
        {
            var reader = new Utf8JsonReader(raw);
            if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject)
            {
                throw new DecodeException("The body is not a JSON object.");
            }

            var names = new HashSet<string>(StringComparer.Ordinal);
            while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
            {
                var name = reader.GetString()!;
                if (!names.Add(name))
                {
                    throw new DecodeException($"The body repeats the property {name}.");
                }

                reader.Read();
                var text = reader.TokenType == JsonTokenType.String ? reader.GetString() : null;
                switch (name)
                {
                    case "event_id":
                        if (text is null)
                        {
                            throw new DecodeException("The body's event_id is not a string.");
                        }

                        hasEventId = true;
                        eventId = text;
                        break;
                    case "event_type":
                        eventType = text;
                        break;
                    case "environment":
                        environment = text;
                        break;
                }

                reader.Skip();
            }

            while (reader.Read()) { }
        }
        catch (Exception error)
            when (error is JsonException or ArgumentException or InvalidOperationException)
        {
            throw new DecodeException("The body is not JSON.", error);
        }

        return new Envelope(hasEventId, eventId, eventType, environment);
    }

    private sealed record Envelope(
        bool HasEventId,
        string? EventId,
        string? EventType,
        string? Environment
    );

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
