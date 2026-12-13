using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace AlsoAsked.Tests.Conformance;

/// <summary>Compares normalised values with expectations: the contract's partial match.</summary>
internal static class Matcher
{
    private static readonly Regex Uuid4 = new(
        "^[0-9a-f]{8}-[0-9a-f]{4}-4[0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$",
        RegexOptions.CultureInvariant
    );

    internal static bool IsUuid4(string? text) => text is not null && Uuid4.IsMatch(text);

    private static bool IsString(JsonNode? node, out string text)
    {
        text = node.Str() ?? string.Empty;
        return node.Str() is not null;
    }

    internal static bool Match(JsonNode? actual, JsonNode? expected)
    {
        if (IsString(expected, out var marker))
        {
            switch (marker)
            {
                case "$any":
                    return true;
                case "$absent":
                    return actual is null;
                case "$uuid4":
                    return actual.Str() is { } id && Uuid4.IsMatch(id);
                default:
                    break;
            }
        }

        switch (expected)
        {
            case null:
                return actual is null;
            case JsonArray wanted:
                return actual is JsonArray have
                    && have.Count == wanted.Count
                    && wanted
                        .Select((item, position) => Match(have[position], item))
                        .All(same => same);
            case JsonObject wantedObject:
                return actual is JsonObject haveObject
                    && wantedObject.All(pair =>
                        Match(
                            haveObject.TryGetPropertyValue(pair.Key, out var item) ? item : null,
                            pair.Value
                        )
                    );
            default:
                return Equal(actual, expected);
        }
    }

    private static bool Equal(JsonNode? actual, JsonNode? expected)
    {
        if (expected.Str() is { } text)
        {
            return actual.Str() == text;
        }

        if (expected.Bool() is { } flag)
        {
            return actual.Bool() == flag;
        }

        if (expected.Num() is { } number)
        {
            return actual.Num() is { } other && other == number;
        }

        return false;
    }

    /// <summary>Lists what an actual value lacks of an expected one.</summary>
    internal static List<string> Missing(JsonNode? actual, JsonNode? expected, string path)
    {
        if (Match(actual, expected))
        {
            return [];
        }

        var output = new List<string>();
        if (expected is JsonObject wantedObject && actual is JsonObject haveObject)
        {
            foreach (var (key, value) in wantedObject)
            {
                if (haveObject.ContainsKey(key))
                {
                    output.AddRange(Missing(haveObject[key], value, $"{path}.{key}"));
                }
                else if (!Match(null, value))
                {
                    output.Add($"{path}.{key} missing");
                }
            }
        }
        else if (expected is JsonArray wanted && actual is JsonArray have)
        {
            if (have.Count != wanted.Count)
            {
                output.Add($"{path} length {have.Count} != {wanted.Count}");
            }

            for (var position = 0; position < wanted.Count; position++)
            {
                output.AddRange(
                    Missing(
                        position < have.Count ? have[position] : null,
                        wanted[position],
                        $"{path}[{position}]"
                    )
                );
            }
        }
        else
        {
            output.Add($"{path}: {actual.Compact()} != {expected.Compact()}");
        }

        return output;
    }

    /// <summary>
    /// Compares a request body with the expected one field by field: the keys in any order, <c>number</c> fields
    /// (latitude, longitude) by value, and every other number by its token, so 2 and 2.0 differ.
    /// </summary>
    internal static bool SameRequestBody(JsonNode? actual, JsonNode? expected, string pointer)
    {
        switch (expected)
        {
            case null:
                return actual is null;
            case JsonObject wantedObject:
                return actual is JsonObject haveObject
                    && haveObject.Count == wantedObject.Count
                    && wantedObject.All(pair =>
                        haveObject.ContainsKey(pair.Key)
                        && SameRequestBody(
                            haveObject[pair.Key],
                            pair.Value,
                            $"{pointer}/{pair.Key}"
                        )
                    );
            case JsonArray wanted:
                return actual is JsonArray have
                    && have.Count == wanted.Count
                    && wanted
                        .Select(
                            (item, position) =>
                                SameRequestBody(have[position], item, $"{pointer}/*")
                        )
                        .All(same => same);
            default:
                break;
        }

        if (expected.Num() is { } number)
        {
            if (actual.Num() is not { } other || other != number)
            {
                return false;
            }

            return pointer is "/latitude" or "/longitude"
                || IsIntegerToken(actual) == IsIntegerToken(expected);
        }

        return Equal(actual, expected);
    }

    private static bool IsIntegerToken(JsonNode? node) =>
        node.NumberText() is { } text && text.IndexOfAny(['.', 'e', 'E']) < 0;
}
