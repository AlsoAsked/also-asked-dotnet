using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.Json.Nodes;

namespace AlsoAsked.Tests.Conformance;

/// <summary>Small helpers over <see cref="JsonNode"/>, which the scenario files are read into.</summary>
internal static class JsonUtil
{
    internal static JsonNode? ReadFile(string path) => JsonNode.Parse(File.ReadAllText(path));

    internal static JsonNode? At(this JsonNode? node, string key) =>
        node is JsonObject obj && obj.TryGetPropertyValue(key, out var value) ? value : null;

    internal static bool Has(this JsonNode? node, string key) =>
        node is JsonObject obj && obj.ContainsKey(key);

    internal static string? Str(this JsonNode? node) =>
        node is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

    internal static bool? Bool(this JsonNode? node) =>
        node is JsonValue value && value.TryGetValue<bool>(out var flag) ? flag : null;

    internal static double? Num(this JsonNode? node) =>
        node.NumberText() is { } text
        && double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var number)
            ? number
            : null;

    internal static IEnumerable<JsonNode?> Items(this JsonNode? node) =>
        node is JsonArray array ? array : [];

    internal static IEnumerable<string> Strings(this JsonNode? node)
    {
        foreach (var item in node.Items())
        {
            if (item.Str() is { } text)
            {
                yield return text;
            }
        }
    }

    internal static IEnumerable<KeyValuePair<string, JsonNode?>> Entries(this JsonNode? node) =>
        node is JsonObject obj ? obj : [];

    internal static JsonNode? Clone(this JsonNode? node) => node?.DeepClone();

    /// <summary>The token text of a number: how it was written, so 2 and 2.0 stay apart; null for any other value.</summary>
    internal static string? NumberText(this JsonNode? node)
    {
        if (node is not JsonValue value)
        {
            return null;
        }

        var text = value.ToJsonString();
        return text.Length > 0 && ((text[0] >= '0' && text[0] <= '9') || text[0] == '-')
            ? text
            : null;
    }

    /// <summary>A virtual duration object, <c>{"seconds": n}</c>, in milliseconds; null when it isn't one.</summary>
    internal static double? SecondsToMilliseconds(this JsonNode? node) =>
        node.Has("seconds") ? node.At("seconds").Num() * 1000 : null;

    internal static string Compact(this JsonNode? node) => node?.ToJsonString() ?? "null";
}
