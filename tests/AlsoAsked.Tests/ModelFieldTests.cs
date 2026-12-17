using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using AlsoAsked.Internal.Decoding;
using AlsoAsked.Internal.Http;
using AlsoAsked.Internal.WebhookEvents;
using AlsoAsked.Tests.Conformance;
using Xunit;

namespace AlsoAsked.Tests;

/// <summary>Each model, its wire DTO and the contract's field list name the same fields, so a new field can't skip the mapper.</summary>
public sealed class ModelFieldTests
{
    private static readonly (string Model, Type Public, Type? Dto)[] Models =
    [
        ("Search", typeof(Search), typeof(SearchDto)),
        ("SearchSummary", typeof(SearchSummary), typeof(SearchSummaryDto)),
        ("SearchPage", typeof(SearchPage), typeof(SearchPageDto)),
        ("Query", typeof(Query), typeof(QueryDto)),
        ("Result", typeof(Result), typeof(ResultDto)),
        ("Account", typeof(Account), typeof(AccountDto)),
        ("FieldError", typeof(FieldError), null),
        ("WebhookEvent", typeof(WebhookEvent), null),
        ("Coordinates", typeof(Coordinates), null),
        ("RateLimit", typeof(RateLimit), null),
        ("ResponseMeta", typeof(ResponseMeta), null),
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

    [Fact]
    public void CoordinatesWithNullOrAnotherTypeAreNotEqual()
    {
        var coordinates = new Coordinates(51.5072, -0.1276);
        object?[] others = [null, "51.5072,-0.1276"];

        foreach (var other in others)
        {
            Assert.False(coordinates.Equals(other));
        }

        Assert.Equal(coordinates.GetHashCode(), new Coordinates(51.5072, -0.1276).GetHashCode());
    }

    public static TheoryData<string> ModelNames() => [.. Models.Select(model => model.Model)];

    [Theory]
    [MemberData(nameof(ModelNames))]
    public void TheModelAndItsDtoHaveExactlyTheFieldsOfTheContract(string name)
    {
        Assert.SkipUnless(Corpus.Present, "The conformance directory is empty.");
        var (_, publicType, dtoType) = Models.Single(model => model.Model == name);
        var manifest = JsonNode.Parse(
            File.ReadAllText(Path.Combine(Corpus.ConformanceDir, "spec", "models.json"))
        )!["models"]!.AsObject();
        Assert.Equal(
            manifest.Select(pair => pair.Key).Order(StringComparer.Ordinal),
            Models.Select(model => model.Model).Order(StringComparer.Ordinal)
        );
        var fields = manifest[name]!["fields"]!.AsArray();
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
        var allProperties = publicType
            .GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Select(property => property.Name)
            .Where(property => property != "Meta")
            .ToList();
        var writable = publicType
            .GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(property => property.GetSetMethod(nonPublic: true) is not null)
            .Select(property => property.Name)
            .Where(property => property != "Meta")
            .ToList();
        var properties = writable.Count > 0 ? writable : allProperties;

        Assert.Equal(
            concepts.Order(StringComparer.Ordinal),
            properties.Order(StringComparer.Ordinal)
        );
        if (dtoType is not null)
        {
            var dtoWires = dtoType
                .GetProperties()
                .Select(property => property.GetCustomAttribute<JsonPropertyNameAttribute>()!.Name);
            Assert.Equal(
                wires.Order(StringComparer.Ordinal),
                dtoWires.Order(StringComparer.Ordinal)
            );
        }
    }

    private static string Pascal(string concept) =>
        char.ToUpperInvariant(concept[0]) + concept.Substring(1);

    [Fact]
    public void MissingFieldsDecodeToTheManifestDefaults()
    {
        Assert.SkipUnless(Corpus.Present, "The conformance directory is empty.");
        var types = Models.ToDictionary(model => model.Model, model => model.Public);
        types["FieldError"] = typeof(FieldError);
        types["WebhookEvent"] = typeof(WebhookEvent);
        var meta = new ResponseMeta();
        var models = JsonNode.Parse(
            File.ReadAllText(Path.Combine(Corpus.ConformanceDir, "spec", "models.json"))
        )!["models"]!.AsObject();
        var defaults = new Dictionary<string, object>
        {
            ["Search"] = Mapper.DecodeSearch(Utf8("""{"id":"id"}"""), null),
            ["SearchSummary"] = Mapper
                .DecodePage(Utf8("""{"results":[{"id":"id"}]}"""), meta)
                .Results[0],
            ["SearchPage"] = Mapper.DecodePage(Utf8("{}"), meta),
            ["Query"] = Mapper.DecodeSearch(Utf8("""{"id":"id","queries":[{}]}"""), null).Queries[
                0
            ],
            ["Result"] = Mapper
                .DecodeSearch(Utf8("""{"id":"id","queries":[{"results":[{}]}]}"""), null)
                .Queries[0]
                .Results[0],
            ["Account"] = Mapper.DecodeAccount(Utf8("""{"id":"id"}"""), meta),
            ["FieldError"] = TypedBody.Parse(Utf8("""{"errors":[{}]}""")).Errors[0],
            ["WebhookEvent"] = WebhookDecode.Decode(Utf8("""{"id":"id","event_id":"event-1"}""")),
            ["Coordinates"] = new Coordinates(0, 0),
            ["RateLimit"] = new RateLimit(),
            ["ResponseMeta"] = new ResponseMeta(),
        };
        foreach (var (name, instance) in defaults)
        {
            var publicType = types[name];
            foreach (var node in models[name]!["fields"]!.AsArray())
            {
                var field = node!.AsObject();
                if (!field.TryGetPropertyValue("missing", out var missing))
                {
                    continue;
                }
                var concept = (string)field["concept"]!;
                var property = publicType.GetProperty(Pascal(concept))!;
                var actual = property.GetValue(instance);
                if (missing is null)
                {
                    Assert.Null(actual);
                    continue;
                }
                if (name == "WebhookEvent" && concept == "search")
                {
                    var search = Assert.IsType<Search>(actual);
                    var searchDefaults = (Search)defaults["Search"];
                    Assert.Equal(searchDefaults.Id, search.Id);
                    Assert.Equal(searchDefaults.Language, search.Language);
                    Assert.Equal(searchDefaults.Coordinates, search.Coordinates);
                    Assert.Equal(searchDefaults.Status, search.Status);
                    Assert.Equal(searchDefaults.Deleted, search.Deleted);
                    Assert.Equal(searchDefaults.Depth, search.Depth);
                    Assert.Equal(searchDefaults.Cached, search.Cached);
                    Assert.Equal(searchDefaults.CreatedAt, search.CreatedAt);
                    Assert.Equal(searchDefaults.UpdatedAt, search.UpdatedAt);
                    Assert.Equal(searchDefaults.CachedAt, search.CachedAt);
                    Assert.Equal(searchDefaults.Queries.Count, search.Queries.Count);
                    continue;
                }
                var json = missing.ToJsonString();
                if (json == "\"error\"" || json == "\"malformed\"")
                {
                    continue;
                }
                if (json == "\"1970-01-01T00:00:00Z\"")
                {
                    Assert.Equal(new DateTimeOffset(1970, 1, 1, 0, 0, 0, TimeSpan.Zero), actual);
                }
                else if (json == "\"derived\"")
                {
                    Assert.Equal("v1", actual);
                }
                else if (missing is JsonArray)
                {
                    Assert.Empty(((IEnumerable)actual!).Cast<object>());
                }
                else if (json is "true" or "false")
                {
                    Assert.Equal(json == "true", actual);
                }
                else if (json.StartsWith('"'))
                {
                    Assert.Equal((string)missing!, actual);
                }
                else
                {
                    Assert.Equal(
                        long.Parse(json, CultureInfo.InvariantCulture),
                        Convert.ToInt64(actual, CultureInfo.InvariantCulture)
                    );
                }
            }
        }
    }

    public static TheoryData<string> RequiredIdFailures() =>
        [
            "{}",
            """{"id":null}""",
            """{"id":12345}""",
            """{"id":true}""",
            """{"id":[]}""",
            """{"id":{}}""",
        ];

    [Theory]
    [MemberData(nameof(RequiredIdFailures))]
    public void DecodersRejectMissingNullAndNonStringRequiredIds(string body)
    {
        Assert.Throws<DecodeException>(() => Mapper.DecodeSearch(Utf8(body), null));
        Assert.Throws<DecodeException>(() =>
            Mapper.DecodePage(Utf8("{\"results\":[" + body + "]}"), new ResponseMeta())
        );
        Assert.Throws<DecodeException>(() => Mapper.DecodeAccount(Utf8(body), new ResponseMeta()));
        Assert.Throws<WebhookMalformedBodyException>(() => WebhookDecode.Decode(Utf8(body)));
    }

    private static byte[] Utf8(string text) => Encoding.UTF8.GetBytes(text);
}
