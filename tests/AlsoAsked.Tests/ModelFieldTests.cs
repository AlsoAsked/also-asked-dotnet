using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using AlsoAsked.Internal.Decoding;
using AlsoAsked.Tests.Conformance;
using Xunit;

namespace AlsoAsked.Tests;

/// <summary>Each model, its wire DTO and the contract's field list name the same fields, so a new field can't skip the mapper.</summary>
public sealed class ModelFieldTests
{
    private static readonly (string Model, Type Public, Type Dto)[] Models =
    [
        ("Search", typeof(Search), typeof(SearchDto)),
        ("SearchSummary", typeof(SearchSummary), typeof(SearchSummaryDto)),
        ("SearchPage", typeof(SearchPage), typeof(SearchPageDto)),
        ("Query", typeof(Query), typeof(QueryDto)),
        ("Result", typeof(Result), typeof(ResultDto)),
        ("Account", typeof(Account), typeof(AccountDto)),
    ];

    [Fact]
    public void CoordinatesWithTheSameValuesAreEqual()
    {
        Assert.Equal(new Coordinates(51.5072, -0.1276), new Coordinates(51.5072, -0.1276));
        Assert.Equal(
            new Coordinates(51.5072, -0.1276).GetHashCode(),
            new Coordinates(51.5072, -0.1276).GetHashCode()
        );
        Assert.NotEqual(new Coordinates(51.5072, -0.1276), new Coordinates(51.5072, 0.1276));
    }

    public static TheoryData<string> ModelNames() => [.. Models.Select(model => model.Model)];

    [Theory]
    [MemberData(nameof(ModelNames))]
    public void TheModelAndItsDtoHaveExactlyTheFieldsOfTheContract(string name)
    {
        Assert.SkipUnless(Corpus.Present, "The conformance directory is empty.");
        var (_, publicType, dtoType) = Models.Single(model => model.Model == name);
        var fields = JsonNode.Parse(
            File.ReadAllText(Path.Combine(Corpus.ConformanceDir, "spec", "models.json"))
        )!["models"]![name]!["fields"]!.AsArray();
        var concepts = new List<string>();
        var wires = new List<string>();
        foreach (var field in fields)
        {
            concepts.Add(Pascal((string)field!["concept"]!));
            var wire = field["wire"]!;
            wires.AddRange(
                wire is JsonArray many ? many.Select(item => (string)item!) : [(string)wire!]
            );
        }

        // Meta is the response's metadata, not a wire field; the properties without a setter are helpers.
        var properties = publicType
            .GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(property => property.GetSetMethod(nonPublic: true) is not null)
            .Select(property => property.Name)
            .Where(property => property != "Meta");
        var dtoWires = dtoType
            .GetProperties()
            .Select(property => property.GetCustomAttribute<JsonPropertyNameAttribute>()!.Name);

        Assert.Equal(
            concepts.Order(StringComparer.Ordinal),
            properties.Order(StringComparer.Ordinal)
        );
        Assert.Equal(wires.Order(StringComparer.Ordinal), dtoWires.Order(StringComparer.Ordinal));
    }

    private static string Pascal(string concept) =>
        char.ToUpperInvariant(concept[0]) + concept.Substring(1);
}
