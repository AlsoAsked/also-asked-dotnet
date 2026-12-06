using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Loader;
using System.Text.Json;

namespace AlsoAsked.Tools.Surface;

/// <summary>
/// Lists the public surface of AlsoAsked.dll for <c>conformance/tools/surface.py check --language dotnet</c>:
/// public types, their public declared members (constructors, properties, fields and methods, without overrides of
/// members declared outside the assembly), each callable's parameters, the namespaces other than the root, and the
/// parent of each type that extends another type of the assembly.
/// </summary>
internal static class Program
{
    private const string RootNamespace = "AlsoAsked";

    private const BindingFlags Declared =
        BindingFlags.Public
        | BindingFlags.Instance
        | BindingFlags.Static
        | BindingFlags.DeclaredOnly;

    private static int Main(string[] args)
    {
        if (args.Length != 2)
        {
            Console.Error.WriteLine("Usage: Surface <path to AlsoAsked.dll> <output surface.json>");
            return 2;
        }

        var context = new AssemblyLoadContext("surface", isCollectible: true);
        var assembly = context.LoadFromAssemblyPath(Path.GetFullPath(args[0]));
        var entries = new List<(string[] Owner, string Symbol, string Kind)>();
        var parents = new SortedDictionary<string, string>(StringComparer.Ordinal);
        Collect(assembly, entries, parents);
        Write(args[1], entries, parents);
        context.Unload();
        return 0;
    }

    private static void Collect(
        Assembly assembly,
        List<(string[] Owner, string Symbol, string Kind)> entries,
        SortedDictionary<string, string> parents
    )
    {
        var types = assembly
            .GetExportedTypes()
            .OrderBy(type => type.FullName, StringComparer.Ordinal)
            .ToList();

        foreach (
            var space in types
                .Select(type => type.Namespace!)
                .Where(space => !string.Equals(space, RootNamespace, StringComparison.Ordinal))
                .Distinct(StringComparer.Ordinal)
        )
        {
            entries.Add(([], space, "namespace"));
        }

        foreach (var type in types)
        {
            var name = Name(type);
            entries.Add(([], name, TypeKind(type)));
            if (type.BaseType is { } parent && parent.Assembly == assembly)
            {
                parents[name] = Name(parent);
            }

            AddMembers(assembly, entries, type, name);
        }
    }

    private static void AddMembers(
        Assembly assembly,
        List<(string[] Owner, string Symbol, string Kind)> entries,
        Type type,
        string name
    )
    {
        foreach (var constructor in type.GetConstructors(Declared))
        {
            entries.Add(([name], ".ctor", "constructor"));
            AddParameters(entries, name, ".ctor", constructor);
        }

        foreach (var property in type.GetProperties(Declared))
        {
            entries.Add(([name], property.Name, "property"));
        }

        foreach (var field in type.GetFields(Declared))
        {
            entries.Add(([name], field.Name, field.IsLiteral ? "constant" : "field"));
        }

        foreach (var method in type.GetMethods(Declared))
        {
            if (
                method.IsSpecialName
                || method.GetBaseDefinition().DeclaringType?.Assembly != assembly
            )
            {
                continue;
            }

            entries.Add(([name], method.Name, method.IsStatic ? "static method" : "method"));
            AddParameters(entries, name, method.Name, method);
        }
    }

    private static void Write(
        string path,
        List<(string[] Owner, string Symbol, string Kind)> entries,
        SortedDictionary<string, string> parents
    )
    {
        using (var stream = File.Create(path))
        using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true }))
        {
            writer.WriteStartObject();
            writer.WriteString("language", "dotnet");
            writer.WriteStartArray("entries");
            foreach (
                var (owner, symbol, kind) in entries.DistinctBy(entry =>
                    (string.Join('\0', entry.Owner), entry.Symbol)
                )
            )
            {
                writer.WriteStartObject();
                writer.WriteStartArray("owner");
                foreach (var part in owner)
                {
                    writer.WriteStringValue(part);
                }

                writer.WriteEndArray();
                writer.WriteString("symbol", symbol);
                writer.WriteString("kind", kind);
                writer.WriteEndObject();
            }

            writer.WriteEndArray();
            writer.WriteStartObject("parents");
            foreach (var (child, parent) in parents)
            {
                writer.WriteString(child, parent);
            }

            writer.WriteEndObject();
            writer.WriteEndObject();
        }
    }

    private static string Name(Type type) => type.FullName!.Replace('+', '.');

    private static string TypeKind(Type type)
    {
        for (var current = type.BaseType; current is not null; current = current.BaseType)
        {
            if (string.Equals(current.FullName, "System.Exception", StringComparison.Ordinal))
            {
                return "error class";
            }
        }

        return type.IsEnum ? "enum" : "class";
    }

    private static void AddParameters(
        List<(string[] Owner, string Symbol, string Kind)> entries,
        string owner,
        string member,
        MethodBase method
    )
    {
        foreach (var parameter in method.GetParameters())
        {
            entries.Add(([owner, member], parameter.Name!, "parameter"));
        }
    }
}
