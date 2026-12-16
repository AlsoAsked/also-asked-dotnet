using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization.Metadata;
using System.Text.RegularExpressions;
using System.Threading;

namespace AlsoAsked.Tests.Conformance;

/// <summary>Checks what a step produced against the scenario's expectation of it.</summary>
internal static class OutcomeChecker
{
    private static readonly JsonSerializerOptions FormOptions = new()
    {
        TypeInfoResolver = new DefaultJsonTypeInfoResolver
        {
            Modifiers = { DropReflectionProperties },
        },
    };

    private static readonly HashSet<string> ErrorKeysChecked = new(StringComparer.Ordinal)
    {
        "class",
        "messageContains",
        "messageNotContains",
        "present",
        "absent",
        "fields",
        "secretsAbsent",
        "bodyExcerptLength",
        "argument",
        "hasCause",
        "serialisedKeeps",
        "serialisedDrops",
        "searchInputsOmit",
    };

    private static readonly HashSet<string> ErrorExpectationKeys = new(StringComparer.Ordinal)
    {
        "class",
        "type",
        "statusCode",
        "retryable",
        "reason",
        "requestId",
        "rayId",
        "requestIds",
        "rayIds",
        "attempts",
        "fieldErrors",
        "searchId",
        "page",
        "idempotencyKey",
        "retryBefore",
        "firstSentAt",
        "retryAfter",
        "rateLimit",
        "credits",
        "contentType",
        "bodyExcerptLength",
        "location",
        "argument",
        "fields",
        "present",
        "absent",
        "messageContains",
        "messageNotContains",
        "secretsAbsent",
        "hasCause",
        "serialisedKeeps",
        "serialisedDrops",
        "searchInputsOmit",
    };

    private static readonly string[] StepKeys =
    [
        "value",
        "meta",
        "error",
        "cancelled",
        "stringFormsOmit",
        "secretsAbsent",
    ];

    private static readonly Regex SentenceBreak = new(
        @"(?<=[.!?])\s+",
        RegexOptions.CultureInvariant
    );

    /// <summary>The string and serialised forms of an error and its cause chain.</summary>
    internal static List<string> SecretForms(object? value)
    {
        var forms = new List<string>();
        var depth = 0;
        for (var current = value; current is not null && depth < 8; depth++)
        {
            forms.AddRange(Forms(current));
            current = (current as Exception)?.InnerException;
        }

        return forms;
    }

    private static IEnumerable<string> Forms(object value)
    {
        yield return value.ToString() ?? string.Empty;
        yield return JsonSerializer.Serialize(value, value.GetType(), FormOptions);
    }

    // Reflection members of an exception (TargetSite and its kin) and a cancellation token (whose wait handle throws
    // once its source is disposed) can't be serialised and hold nothing a secret could be in; every other property is
    // part of the serialised form, and a value that fails here fails the check.
    private static void DropReflectionProperties(JsonTypeInfo info)
    {
        for (var index = info.Properties.Count - 1; index >= 0; index--)
        {
            var type = info.Properties[index].PropertyType;
            if (
                typeof(MemberInfo).IsAssignableFrom(type)
                || type == typeof(Type)
                || type == typeof(CancellationToken)
            )
            {
                info.Properties.RemoveAt(index);
            }
        }
    }

    /// <summary>Returns the first secret that appears, raw or trimmed, in one of the forms, or null.</summary>
    internal static string? LeakedSecret(
        IEnumerable<string> secrets,
        IReadOnlyCollection<string> forms
    ) =>
        secrets.FirstOrDefault(secret =>
            new[] { secret, secret.Trim() }
                .Where(text => text.Length > 0)
                .Any(text => forms.Any(form => form.Contains(text, StringComparison.Ordinal)))
        );

    /// <summary>Returns the first text that a string form shows, or null.</summary>
    internal static string? FirstShown(IEnumerable<string> texts, IEnumerable<string> forms) =>
        texts.FirstOrDefault(text =>
            text.Length > 0 && forms.Any(form => form.Contains(text, StringComparison.Ordinal))
        );

    internal static List<string> RepeatedSentences(string message)
    {
        var sentences = SentenceBreak
            .Split(message)
            .Select(part => part.Trim())
            .Where(part => part.Length > 0)
            .ToList();
        return sentences
            .Distinct(StringComparer.Ordinal)
            .Where(sentence => sentences.Count(item => item == sentence) > 1)
            .Select(sentence => $"message repeats {JsonValue.Create(sentence).Compact()}")
            .ToList();
    }

    /// <summary>Checks that the named steps all returned values and that no two returned the same normalised value.</summary>
    internal static List<string> CheckDistinctSteps(
        IEnumerable<string> stepIds,
        IReadOnlyDictionary<string, object?> steps
    )
    {
        var failures = new List<string>();
        var seen = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var id in stepIds)
        {
            if (
                !steps.TryGetValue(id, out var value)
                || value is null
                || value is Exception
                || Normaliser.Value(value) is not { } normalized
            )
            {
                failures.Add($"distinctSteps: step {id} returned no value");
                continue;
            }

            var text = normalized.ToJsonString();
            if (seen.TryGetValue(text, out var earlier))
            {
                failures.Add($"distinctSteps: steps {earlier} and {id} returned the same value");
            }
            else
            {
                seen[text] = id;
            }
        }

        return failures;
    }

    private static Dictionary<string, string> ValuesFor(
        Exception error,
        IReadOnlyDictionary<string, string> baseValues
    )
    {
        var output = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var pair in baseValues)
        {
            output[pair.Key] = pair.Value;
        }
        if (Read(error, "IdempotencyKey") is string key)
        {
            output["idempotencyKey"] = key;
        }

        if (Read(error, "SearchId") is string searchId)
        {
            output["searchId"] = searchId;
        }

        return output;
    }

    private static object? Read(object target, string property) =>
        target
            .GetType()
            .GetProperty(property, BindingFlags.Public | BindingFlags.Instance)
            ?.GetValue(target);

    internal static List<string> CheckError(
        string stepId,
        object? actual,
        JsonNode want,
        IReadOnlyDictionary<string, string> values,
        IReadOnlyCollection<string> secrets
    )
    {
        if (actual is not Exception error)
        {
            return
            [
                $"{stepId}: expected error {want.At("class").Str()}, got {actual?.GetType().Name ?? "null"}",
            ];
        }

        var failures = new List<string>();
        var dump = Normaliser.Error(error);
        if (dump["class"].Str() != want.At("class").Str())
        {
            failures.Add($"{stepId}: error {dump["class"].Str()} != {want.At("class").Str()}");
        }

        foreach (var (key, value) in want.Entries())
        {
            if (!ErrorExpectationKeys.Contains(key))
            {
                failures.Add($"{stepId}: unknown expectation {key}");
                continue;
            }

            var found = dump.TryGetPropertyValue(key, out var item) ? item : null;
            if (!ErrorKeysChecked.Contains(key) && !Matcher.Match(found, value))
            {
                failures.Add($"{stepId}: {key} {found.Compact()} != {value.Compact()}");
            }
        }

        if (want.Has("bodyExcerptLength"))
        {
            var length = (dump["bodyExcerpt"].Str() ?? string.Empty).Count(character =>
                !char.IsLowSurrogate(character)
            );
            if (length != want.At("bodyExcerptLength").Num())
            {
                failures.Add(
                    $"{stepId}: bodyExcerpt length {length} != {want.At("bodyExcerptLength").Compact()}"
                );
            }
        }

        if (want.Has("argument"))
        {
            var wanted = want.At("argument");
            var argument = dump["argument"].Str() ?? string.Empty;
            var ok = wanted.Str() is { } literal
                ? argument == Corpus.Fill(literal, values)
                : Regex.IsMatch(
                    argument,
                    wanted.At("pattern").Str()!,
                    RegexOptions.CultureInvariant
                );
            if (!ok)
            {
                failures.Add($"{stepId}: argument {argument} != {wanted.Compact()}");
            }
        }

        foreach (var (name, value) in want.At("fields").Entries())
        {
            var found = dump.TryGetPropertyValue(name, out var item) ? item : null;
            if (!Matcher.Match(found, value))
            {
                failures.Add($"{stepId}: field {name} {found.Compact()} != {value.Compact()}");
            }
        }

        foreach (var name in want.At("present").Strings().Where(name => dump[name] is null))
        {
            failures.Add($"{stepId}: present {name} missing");
        }

        foreach (var name in want.At("absent").Strings().Where(name => dump[name] is not null))
        {
            failures.Add($"{stepId}: absent {name} present");
        }

        failures.AddRange(CheckCause(stepId, error, dump, want));
        failures.AddRange(CheckMessage(stepId, error, dump, want, values));
        if (
            want.At("secretsAbsent").Bool() == true
            && LeakedSecret(secrets, SecretForms(error)) is not null
        )
        {
            failures.Add($"{stepId}: secretsAbsent a secret appears in error forms");
        }

        return failures;
    }

    /// <summary>
    /// Checks the cause and serialisation keys (CONTRACT.md, "Scenario sources"): <c>hasCause</c> against the error's
    /// <c>InnerException</c>, the <c>errorField.cause</c> row, and <c>searchInputsOmit</c> against the JSON of the
    /// normalised <c>searchInputs</c>. .NET errors have no serialisation round trip, so <c>serialisedKeeps</c> and
    /// <c>serialisedDrops</c> are not checked.
    /// </summary>
    internal static List<string> CheckCause(
        string stepId,
        Exception error,
        JsonObject dump,
        JsonNode want
    )
    {
        var failures = new List<string>();
        if (
            want.At("hasCause").Bool() is { } hasCause
            && hasCause != (error.InnerException is not null)
        )
        {
            failures.Add(
                $"{stepId}: hasCause {(error.InnerException is not null ? "true" : "false")} != {(hasCause ? "true" : "false")}"
            );
        }

        var inputs = dump["searchInputs"].Compact();
        if (FirstShown(want.At("searchInputsOmit").Strings(), [inputs]) is { } shown)
        {
            failures.Add(
                $"{stepId}: searchInputsOmit {JsonValue.Create(shown).Compact()} appears in searchInputs"
            );
        }

        return failures;
    }

    private static List<string> CheckMessage(
        string stepId,
        Exception error,
        JsonObject dump,
        JsonNode want,
        IReadOnlyDictionary<string, string> values
    )
    {
        var failures = new List<string>();
        var message = dump["message"].Str() ?? string.Empty;
        var stepValues = ValuesFor(error, values);
        foreach (var text in want.At("messageContains").Strings())
        {
            var part = Corpus.Fill(text, stepValues);
            if (!message.Contains(part, StringComparison.Ordinal))
            {
                failures.Add($"{stepId}: message lacks {JsonValue.Create(part).Compact()}");
            }
        }

        foreach (var text in want.At("messageNotContains").Strings())
        {
            var forbidden = Corpus.Fill(text, stepValues);
            if (FirstShown([forbidden], [message]) is not null)
            {
                failures.Add($"{stepId}: message contains {JsonValue.Create(text).Compact()}");
            }
        }

        failures.AddRange(RepeatedSentences(message).Select(problem => $"{stepId}: {problem}"));
        return failures;
    }

    internal static List<string> CheckMeta(string stepId, object? actual, JsonNode want)
    {
        var meta = actual switch
        {
            ResponseMeta own => own,
            Account account => account.Meta,
            Search search => search.Meta,
            SearchPage page => page.Meta,
            _ => null,
        };
        if (meta is null)
        {
            return [$"{stepId}: meta missing"];
        }

        var failures = new List<string>();
        var dump = Normaliser.Meta(meta);
        foreach (var name in want.At("present").Strings().Where(name => dump[name] is null))
        {
            failures.Add($"{stepId}: meta.{name} missing");
        }

        foreach (var name in want.At("absent").Strings())
        {
            if (name == "replayed" && dump[name].Bool() == false)
            {
                continue;
            }

            if (dump[name] is not null)
            {
                failures.Add($"{stepId}: meta.{name} present");
            }
        }

        foreach (
            var (name, value) in want.Entries()
                .Where(pair => pair.Key is not ("present" or "absent"))
        )
        {
            if (!Matcher.Match(dump.TryGetPropertyValue(name, out var item) ? item : null, value))
            {
                failures.Add($"{stepId}: meta.{name} mismatch");
            }
        }

        return failures;
    }

    /// <summary>The forms the <c>stringFormsOmit</c> rule names: <c>ToString()</c> and the debugger display.</summary>
    private static IEnumerable<string> StringForms(object value, string omitted)
    {
        yield return value.ToString() ?? string.Empty;
        var display = value.GetType().GetCustomAttribute<DebuggerDisplayAttribute>()?.Value;
        if (display is not null && display.Contains("{" + omitted, StringComparison.Ordinal))
        {
            // The display expression reads the omitted property, so its text shows the value.
            yield return Convert.ToString(Read(value, omitted), CultureInfo.InvariantCulture)
                ?? string.Empty;
        }
    }

    private static List<string> CheckValue(
        string stepId,
        object? actual,
        JsonNode expected,
        IReadOnlyCollection<string> secrets
    )
    {
        var failures = Matcher.Missing(Normaliser.Value(actual), expected.At("value"), stepId);
        foreach (var name in expected.At("stringFormsOmit").Strings())
        {
            var property = char.ToUpperInvariant(name[0]) + name.Substring(1);
            var text = Convert.ToString(
                actual is null ? null : Read(actual, property),
                CultureInfo.InvariantCulture
            ) ?? string.Empty;
            if (actual is not null && FirstShown([text], StringForms(actual, property)) is not null)
            {
                failures.Add($"{stepId}: stringFormsOmit {name} appears in a string form");
            }
        }

        if (
            expected.At("secretsAbsent").Bool() == true
            && actual is not null
            && LeakedSecret(secrets, SecretForms(actual)) is not null
        )
        {
            failures.Add($"{stepId}: secretsAbsent a secret appears in the value's forms");
        }

        return failures;
    }

    /// <summary>Checks a step's outcome: an error, a cancellation, or a value with its metadata.</summary>
    internal static List<string> Check(
        string stepId,
        object? actual,
        JsonNode expected,
        JsonNode scenario,
        IReadOnlyDictionary<string, string> values,
        bool cancelRequested
    )
    {
        foreach (var (key, _) in expected.Entries().Where(pair => !StepKeys.Contains(pair.Key)))
        {
            return [$"{stepId}: unknown expectation {key}"];
        }

        if (expected.Has("error"))
        {
            return CheckError(
                stepId,
                actual,
                expected.At("error")!,
                values,
                Corpus.SecretsOf(scenario)
            );
        }

        if (expected.Has("cancelled"))
        {
            // The call must end with the cancellation of the token the runner cancelled, not with some other error.
            return cancelRequested && actual is OperationCanceledException
                ? []
                : [$"{stepId}: expected cancellation, got {Normaliser.ErrorClass(actual)}"];
        }

        if (actual is Exception failure)
        {
            return
            [
                $"{stepId}: unexpected error {Normaliser.ErrorClass(failure)}: {failure.Message}",
            ];
        }

        var failures = new List<string>();
        if (expected.Has("meta"))
        {
            failures.AddRange(CheckMeta(stepId, actual, expected.At("meta")!));
        }

        if (expected.Has("value"))
        {
            failures.AddRange(CheckValue(stepId, actual, expected, Corpus.SecretsOf(scenario)));
        }

        return failures;
    }
}
