using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using AlsoAsked.Testing;

namespace AlsoAsked.Tests.Conformance;

/// <summary>Resolves a step's arguments and makes the call it names on a client.</summary>
internal static class StepCaller
{
    private static readonly string[] SearchArguments =
    [
        "terms",
        "language",
        "region",
        "depth",
        "fresh",
        "notifyWebhooks",
        "coordinates",
        "idempotencyKey",
    ];

    private static readonly string[] OverrideArguments =
    [
        "requestTimeout",
        "maxRetries",
        "maxRetryWait",
    ];

    /// <summary>Resolves an argument: a reference to an earlier step's error field, a tagged number or a duration.</summary>
    internal static object? Resolve(JsonNode? value, IReadOnlyDictionary<string, object?> steps)
    {
        switch (value)
        {
            case null:
                return null;
            case JsonArray array:
                return array.Select(item => Resolve(item, steps)).ToList();
            case JsonObject obj when obj.ContainsKey("$ref"):
                return Reference(
                    obj["$ref"].Str()
                        ?? throw new BindingException("binding $ref must be a string"),
                    steps
                );
            case JsonObject obj when obj.ContainsKey("$number"):
                return obj["$number"].Str() switch
                {
                    "NaN" => double.NaN,
                    "Infinity" => double.PositiveInfinity,
                    "-Infinity" => double.NegativeInfinity,
                    var other => throw new InvalidOperationException($"unknown $number {other}"),
                };
            case JsonObject obj when obj.ContainsKey("seconds"):
                return TimeSpan.FromSeconds(obj["seconds"].Num() ?? 0);
            case JsonObject obj:
                return obj.ToDictionary(pair => pair.Key, pair => Resolve(pair.Value, steps));
            default:
                break;
        }

        if (value.Str() is { } text)
        {
            return text;
        }

        if (value.Bool() is { } flag)
        {
            return flag;
        }

        var token = value.NumberText()!;
        return long.TryParse(
            token,
            NumberStyles.Integer,
            CultureInfo.InvariantCulture,
            out var whole
        )
            ? whole
            : double.Parse(token, CultureInfo.InvariantCulture);
    }

    internal static object? Reference(string reference, IReadOnlyDictionary<string, object?> steps)
    {
        var parts = reference.Split('.');
        if (parts.Length < 2 || parts[0].Length == 0)
        {
            throw new BindingException($"binding {reference}: unsupported reference");
        }

        if (!steps.TryGetValue(parts[0], out var outcome))
        {
            throw new BindingException($"binding {reference}: no step {parts[0]}");
        }

        object? current;
        switch (parts[1])
        {
            case "error":
                current =
                    outcome is Exception
                        ? outcome
                        : throw new BindingException(
                            $"binding {reference}: step {parts[0]} produced no error"
                        );
                break;
            case "value":
                current =
                    outcome is Exception
                        ? throw new BindingException(
                            $"binding {reference}: step {parts[0]} produced an error, not a value"
                        )
                        : outcome;
                break;
            case "meta":
                current =
                    outcome is Exception
                        ? throw new BindingException(
                            $"binding {reference}: step {parts[0]} produced no value meta"
                        )
                    : outcome is ResponseMeta ? outcome
                    : Property(
                        outcome
                            ?? throw new BindingException(
                                $"binding {reference}: step {parts[0]} is null"
                            ),
                        reference,
                        "Meta"
                    );
                break;
            default:
                throw new BindingException(
                    $"binding {reference}: unsupported reference path {parts[1]}"
                );
        }

        if (current is null)
        {
            throw new BindingException(
                $"binding {reference}: {string.Join(".", parts.Take(2))} is null"
            );
        }

        for (var index = 2; index < parts.Length; index++)
        {
            current = Property(current, reference, parts[index]);
            if (current is null)
            {
                throw new BindingException($"binding {reference}: {parts[index]} is null");
            }
        }

        return current;
    }

    private static object? Property(object target, string reference, string part)
    {
        if (part.Length == 0)
        {
            throw new BindingException($"binding {reference}: empty property path");
        }

        var name = char.ToUpperInvariant(part[0]) + part.Substring(1);
        var property = target
            .GetType()
            .GetProperty(name, BindingFlags.Public | BindingFlags.Instance);
        if (property is null)
        {
            throw new BindingException(
                $"binding {reference}: {target.GetType().Name} has no {name}"
            );
        }

        return property.GetValue(target);
    }

    private static void Expect(IDictionary<string, object?> args, params string[] allowed)
    {
        foreach (var name in args.Keys.Where(name => !allowed.Contains(name)))
        {
            throw new InvalidOperationException($"unknown argument {name}");
        }
    }

    private static string? Text(IDictionary<string, object?> args, string name) =>
        args.TryGetValue(name, out var value) ? (string?)value : null;

    private static int? Whole(IDictionary<string, object?> args, string name) =>
        args.TryGetValue(name, out var value) && value is not null
            ? Convert.ToInt32(value, CultureInfo.InvariantCulture)
            : null;

    private static bool? Flag(IDictionary<string, object?> args, string name) =>
        args.TryGetValue(name, out var value) ? (bool?)value : null;

    private static TimeSpan? Duration(IDictionary<string, object?> args, string name) =>
        args.TryGetValue(name, out var value) ? (TimeSpan?)value : null;

    private static IReadOnlyList<string> Terms(IDictionary<string, object?> args) =>
        args["terms"] switch
        {
            string single => [single],
            List<object?> list => list.Select(item => (string)item!).ToList(),
            var other => throw new InvalidOperationException($"unsupported terms {other}"),
        };

    private static SearchOptions Options(IDictionary<string, object?> args)
    {
        Coordinates? coordinates = null;
        if (
            args.TryGetValue("coordinates", out var given)
            && given is Dictionary<string, object?> point
        )
        {
            coordinates = new Coordinates(
                Convert.ToDouble(point["latitude"], CultureInfo.InvariantCulture),
                Convert.ToDouble(point["longitude"], CultureInfo.InvariantCulture)
            );
        }

        return new SearchOptions
        {
            Language = Text(args, "language"),
            Region = Text(args, "region"),
            Depth = Whole(args, "depth"),
            Fresh = Flag(args, "fresh"),
            NotifyWebhooks = Flag(args, "notifyWebhooks"),
            Coordinates = coordinates,
            IdempotencyKey = Text(args, "idempotencyKey"),
        };
    }

    private static RequestOptions RequestOptions(IDictionary<string, object?> args) =>
        new()
        {
            WaitTimeout = Duration(args, "waitTimeout"),
            RequestTimeout = Duration(args, "requestTimeout"),
            MaxRetries = Whole(args, "maxRetries"),
            MaxRetryWait = Duration(args, "maxRetryWait"),
        };

    /// <summary>The lowercase hexadecimal SHA-256 of some bytes, the normalised value of a body (CONTRACT.md, "Normalised values").</summary>
    private static string Sha256Hex(byte[] bytes)
    {
        using var sha = SHA256.Create();
        return BitConverter
            .ToString(sha.ComputeHash(bytes))
            .Replace("-", string.Empty)
            .ToLowerInvariant();
    }

    /// <summary>Makes one call and returns its value; an exception is the caller's to catch.</summary>
    internal static async Task<object?> CallAsync(
        string call,
        JsonNode? rawArgs,
        AlsoAskedClient client,
        IReadOnlyDictionary<string, object?> steps,
        CancellationToken token
    )
    {
        var args = (Resolve(rawArgs ?? new JsonObject(), steps) as Dictionary<string, object?>)!;
        switch (call)
        {
            case "op.performSearch":
                Expect(args, [.. SearchArguments, "waitTimeout", .. OverrideArguments]);
                return await client
                    .PerformSearchAsync(Terms(args), Options(args), RequestOptions(args), token)
                    .ConfigureAwait(false);
            case "op.startSearch":
                Expect(args, [.. SearchArguments, .. OverrideArguments]);
                return await client
                    .StartSearchAsync(Terms(args), Options(args), RequestOptions(args), token)
                    .ConfigureAwait(false);
            case "op.getAccount":
                Expect(args, OverrideArguments);
                return await client
                    .GetAccountAsync(RequestOptions(args), token)
                    .ConfigureAwait(false);
            case "op.getSearch":
                Expect(args, ["searchId", .. OverrideArguments]);
                return await client
                    .GetSearchAsync(Text(args, "searchId")!, RequestOptions(args), token)
                    .ConfigureAwait(false);
            case "op.deleteSearch":
                Expect(args, ["searchId", .. OverrideArguments]);
                return await client
                    .DeleteSearchAsync(Text(args, "searchId")!, RequestOptions(args), token)
                    .ConfigureAwait(false);
            case "op.listSearches":
                Expect(args, ["page", "count", .. OverrideArguments]);
                return await client
                    .ListSearchesAsync(
                        Whole(args, "page"),
                        Whole(args, "count"),
                        RequestOptions(args),
                        token
                    )
                    .ConfigureAwait(false);
            case "helper.waitForSearch":
                Expect(args, ["searchId", "waitTimeout", .. OverrideArguments]);
                return await client
                    .WaitForSearchAsync(Text(args, "searchId")!, RequestOptions(args), token)
                    .ConfigureAwait(false);
            case "helper.iterateSearches":
                Expect(args, ["page", "count", .. OverrideArguments]);
                var items = new List<object?>();
                await foreach (
                    var item in client
                        .IterateSearchesAsync(
                            Whole(args, "page"),
                            Whole(args, "count"),
                            RequestOptions(args),
                            token
                        )
                        .ConfigureAwait(false)
                )
                {
                    items.Add(item);
                }

                return items;
            case "helper.newIdempotencyKey":
                Expect(args);
                return client.NewIdempotencyKey();
            case "helper.sampleWebhookBody":
                Expect(args);
                return new JsonObject
                {
                    ["sha256"] = Sha256Hex(WebhookSigner.SampleBody.ToArray()),
                };
            case "helper.verifyWebhook":
            case "helper.verifyWebhook.request":
                Expect(args, "vector");
                var vector = Corpus.LoadVector(Text(args, "vector")!);
                var form =
                    call == "helper.verifyWebhook.request"
                    || !vector.At("forms").Strings().Contains("raw")
                        ? "stream"
                        : "raw";
                var outcome = await VectorRunner.RunAsync(vector, form).ConfigureAwait(false);
                return outcome.Value is Exception error ? throw error : outcome.Value;
            case "helper.signWebhookForTesting":
                Expect(args, "vector");
                var signed = Corpus.LoadVector(Text(args, "vector")!);
                var timestamp = signed.At("signedWith").Has("signedTimestamp")
                    ? VectorTimestamp(signed.At("signedWith").At("signedTimestamp"))
                    : signed.At("now").Num() ?? 0;
                return WebhookSigner.SignWebhookForTesting(
                    VectorRunner.Body(signed),
                    VectorRunner.Key(signed),
                    DateTimeOffset.FromUnixTimeSeconds((long)timestamp)
                );
            default:
                throw new InvalidOperationException($"unknown call {call}");
        }
    }

    private static double VectorTimestamp(JsonNode? value)
    {
        if (value.Num() is { } number)
        {
            return number;
        }

        if (
            value.Str() is { } text
            && double.TryParse(
                text,
                NumberStyles.Float,
                CultureInfo.InvariantCulture,
                out var parsed
            )
        )
        {
            return parsed;
        }

        throw new InvalidOperationException($"unsupported signedTimestamp {value.Compact()}");
    }
}
