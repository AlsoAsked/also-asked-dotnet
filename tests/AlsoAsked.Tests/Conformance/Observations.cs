using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization.Metadata;

namespace AlsoAsked.Tests.Conformance;

/// <summary>Turns what the SDK returned into the raw outcome observations the central checker reads.</summary>
internal static class Observations
{
    private static readonly JsonSerializerOptions FormOptions = new()
    {
        TypeInfoResolver = new DefaultJsonTypeInfoResolver
        {
            Modifiers = { DropReflectionProperties },
        },
    };

    /// <summary>The outcome of one step or vector call: a value, error, cancellation or binding error.</summary>
    internal static JsonObject Outcome(object? outcome, JsonNode? expected, bool cancelRequested)
    {
        if (outcome is BindingException binding)
        {
            return BindingError(binding);
        }

        if (outcome is Exception error)
        {
            return cancelRequested && error is OperationCanceledException
                ? Cancelled()
                : Error(error, expected);
        }

        return Value(outcome, expected);
    }

    /// <summary>A value outcome with its normalised dump, metadata and the forms an expectation asks for.</summary>
    internal static JsonObject Value(object? value, JsonNode? expected)
    {
        var observation = new JsonObject
        {
            ["kind"] = "value",
            ["type"] = TypeName(value),
            ["value"] = Normaliser.Value(value),
        };
        if (expected.At("secretsAbsent").Bool() == true)
        {
            observation["strings"] = Strings(StringForms(value));
        }

        if (expected.Has("stringFormsOmit"))
        {
            observation["displayStrings"] = Strings(DisplayForms(value));
        }

        var (hasMeta, meta) = MetaOf(value);
        observation["hasMeta"] = hasMeta;
        observation["meta"] = meta;
        return observation;
    }

    /// <summary>An error outcome with its normalised dump, cause marker and the forms an expectation asks for.</summary>
    internal static JsonObject Error(Exception error, JsonNode? expected)
    {
        var wanted = expected.At("error");
        var observation = new JsonObject
        {
            ["kind"] = "error",
            ["type"] = error.GetType().Name,
            ["error"] = Normaliser.Error(error),
            ["cause"] = error.InnerException is not null ? JsonValue.Create(true) : null,
        };
        if (wanted.At("secretsAbsent").Bool() == true)
        {
            observation["strings"] = Strings(StringForms(error));
        }

        if (wanted.Has("serialisedKeeps") || wanted.Has("serialisedDrops"))
        {
            observation["serialised"] = Strings(SerialisedFields(error));
        }

        return observation;
    }

    internal static JsonObject Cancelled() =>
        new() { ["kind"] = "cancelled", ["type"] = "Cancelled" };

    internal static JsonObject BindingError(BindingException error) =>
        new()
        {
            ["kind"] = "binding-error",
            ["type"] = "BindingError",
            ["message"] = error.Message,
        };

    internal static string TypeName(object? value) =>
        value switch
        {
            null => "null",
            JsonArray => "list",
            _ => value.GetType().Name,
        };

    /// <summary>The string, JSON and cause-chain forms a secret must stay out of.</summary>
    internal static List<string> StringForms(object? value)
    {
        var forms = new List<string>();
        if (value is null)
        {
            forms.Add("null");
            return forms;
        }

        var depth = 0;
        for (var current = value; current is not null && depth < 8; depth++)
        {
            forms.Add(current.ToString() ?? string.Empty);
            forms.Add(JsonSerializer.Serialize(current, current.GetType(), FormOptions));
            current = (current as Exception)?.InnerException;
        }

        return forms;
    }

    /// <summary>The .NET string forms: <see cref="object.ToString"/> and the debugger display's property values.</summary>
    internal static List<string> DisplayForms(object? value)
    {
        var forms = new List<string> { value?.ToString() ?? string.Empty };
        if (value is null)
        {
            return forms;
        }

        var display = value.GetType().GetCustomAttribute<DebuggerDisplayAttribute>()?.Value;
        if (display is null)
        {
            return forms;
        }

        foreach (
            var property in value
                .GetType()
                .GetProperties(BindingFlags.Public | BindingFlags.Instance)
        )
        {
            if (display.Contains("{" + property.Name, StringComparison.Ordinal))
            {
                forms.Add(
                    Convert.ToString(property.GetValue(value), CultureInfo.InvariantCulture)
                        ?? string.Empty
                );
            }
        }

        return forms;
    }

    /// <summary>The non-null concept fields of an error, for the serialisation expectations.</summary>
    internal static List<string> SerialisedFields(Exception error)
    {
        var dump = Normaliser.Error(error);
        var fields = new List<string>();
        foreach (var (name, value) in dump.Entries())
        {
            if (value is not null)
            {
                fields.Add(name);
            }
        }

        return fields;
    }

    internal static JsonArray Strings(IEnumerable<string> items)
    {
        var array = new JsonArray();
        foreach (var item in items)
        {
            array.Add(item);
        }

        return array;
    }

    private static (bool HasMeta, JsonNode? Meta) MetaOf(object? value)
    {
        switch (value)
        {
            case ResponseMeta own:
                return (true, Normaliser.Meta(own));
            case Account account:
                return (true, account.Meta is null ? null : Normaliser.Meta(account.Meta));
            case Search search:
                return (true, search.Meta is null ? null : Normaliser.Meta(search.Meta));
            case SearchPage page:
                return (true, page.Meta is null ? null : Normaliser.Meta(page.Meta));
            case SearchSummary:
                return (true, null);
            default:
                return (false, null);
        }
    }

    // Reflection members of an exception (TargetSite and its kin) and a cancellation token (whose wait handle throws
    // once its source is disposed) can't be serialised and hold nothing a secret could be in; every other property is
    // part of the serialised form.
    private static void DropReflectionProperties(JsonTypeInfo info)
    {
        for (var index = info.Properties.Count - 1; index >= 0; index--)
        {
            var type = info.Properties[index].PropertyType;
            if (
                typeof(MemberInfo).IsAssignableFrom(type)
                || type == typeof(Type)
                || type == typeof(System.Threading.CancellationToken)
            )
            {
                info.Properties.RemoveAt(index);
            }
        }
    }
}
