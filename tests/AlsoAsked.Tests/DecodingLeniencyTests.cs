using System;
using System.Threading.Tasks;
using Xunit;
using static AlsoAsked.Tests.Support.ScriptedClient;

namespace AlsoAsked.Tests;

/// <summary>Wrong-typed, fractional and out-of-range wire values decode like missing fields.</summary>
public sealed class DecodingLeniencyTests
{
    private const string SearchId = "k3N8y7xBDvJMlXgY6JpzKr14jGZamoQg";

    private const string Path = "/search/" + SearchId;

    public static TheoryData<string, long> LongTokens() =>
        [
            ("52", 52),
            ("52.0", 52),
            ("1.1e2", 110),
            ("3.9", 0),
            ("9223372036854775807", long.MaxValue),
            ("9223372036854775808", 0),
            ("-9223372036854775808", long.MinValue),
            ("1e999", 0),
            ("\"52\"", 0),
            ("true", 0),
            ("null", 0),
            ("[]", 0),
            ("{}", 0),
        ];

    public static TheoryData<string, int?> IntTokens() =>
        [
            ("52", 52),
            ("52.0", 52),
            ("1.1e2", 110),
            ("3.9", null),
            ("2147483647", int.MaxValue),
            ("2147483648", null),
            ("-2147483648", int.MinValue),
            ("1e999", null),
            ("\"2\"", null),
            ("true", null),
            ("null", null),
            ("[]", null),
        ];

    public static TheoryData<string, string, bool, double, double> CoordinateValues() =>
        [
            ("51.5072", "-0.1276", true, 51.5072, -0.1276),
            ("51", "-0", true, 51, 0),
            ("0", "0", true, 0, 0),
            ("51.5", "0", true, 51.5, 0),
            ("\"51.5\"", "0", false, 0, 0),
            ("1e999", "0", false, 0, 0),
            ("true", "0", false, 0, 0),
            ("null", "0", false, 0, 0),
            ("51.5", "false", false, 0, 0),
        ];

    private static async Task<Search> ReadSearch(string body)
    {
        using var scripted = Create(List(Exchange("GET", Path, 200, body)));
        return await scripted.Client.GetSearchAsync(
            SearchId,
            TestContext.Current.CancellationToken
        );
    }

    [Theory]
    [MemberData(nameof(LongTokens))]
    public async Task AccountIntegerFieldsDecodeLikeMissingOnWrongTypeFractionOrOverflow(
        string token,
        long expected
    )
    {
        var body = "{\"id\":\"acc\",\"credits\":" + token + "}";
        using var scripted = Create(List(Exchange("GET", "/account", 200, body)));

        var account = await scripted.Client.GetAccountAsync(TestContext.Current.CancellationToken);

        Assert.Equal(expected, account.Credits);
        Assert.Equal(0, account.PlanCredits);
        Assert.Equal(0, account.PayAsYouGoCredits);
    }

    [Fact]
    public async Task AccountCreditsFromIntegralFloatsAndExponentsDecode()
    {
        var body = """{"id":"acc","credits":52.0,"web_credits":1.1e2,"api_credits":5.2e1}""";
        using var scripted = Create(List(Exchange("GET", "/account", 200, body)));

        var account = await scripted.Client.GetAccountAsync(TestContext.Current.CancellationToken);

        Assert.Equal(52, account.Credits);
        Assert.Equal(110, account.PlanCredits);
        Assert.Equal(52, account.PayAsYouGoCredits);
    }

    [Theory]
    [MemberData(nameof(IntTokens))]
    public async Task SearchDepthDecodesLikeMissingOnWrongTypeFractionOrOverflow(
        string token,
        int? expected
    )
    {
        var search = await ReadSearch("{\"id\":\"" + SearchId + "\",\"depth\":" + token + "}");

        Assert.Equal(expected, search.Depth);
    }

    [Fact]
    public async Task SearchPositionElementsDecodeLikeMissingValues()
    {
        var body =
            "{\"id\":\""
            + SearchId
            + "\",\"status\":\"success\",\"queries\":[{\"term\":\"t\",\"results\":[{\"question\":\"q\",\"position\":[1,2.0,1.1e2,3.5,\"x\",null,true,2147483648]}]}]}";
        var search = await ReadSearch(body);

        Assert.Equal([1, 2, 110, 0, 0, 0, 0, 0], search.Queries[0].Results[0].Position);

        var wrongList = await ReadSearch(
            "{\"id\":\""
                + SearchId
                + "\",\"status\":\"success\",\"queries\":[{\"term\":\"t\",\"results\":[{\"question\":\"q\",\"position\":\"1\"}]}]}"
        );
        Assert.Empty(wrongList.Queries[0].Results[0].Position);
    }

    [Theory]
    [InlineData("false", false)]
    [InlineData("true", true)]
    [InlineData("\"yes\"", false)]
    [InlineData("1", false)]
    [InlineData("null", false)]
    public async Task SearchDeletedDecodesLikeMissingOnWrongType(string token, bool expected)
    {
        var search = await ReadSearch("{\"id\":\"" + SearchId + "\",\"deleted\":" + token + "}");

        Assert.Equal(expected, search.Deleted);
    }

    [Theory]
    [MemberData(nameof(LongTokens))]
    public async Task SearchPageIntegersDecodeLikeMissingOnWrongTypeFractionOrOverflow(
        string token,
        long expected
    )
    {
        var body = "{\"results\":[],\"total\":" + token + ",\"page\":" + token + "}";
        using var scripted = Create(List(Exchange("GET", "/search", 200, body)));

        var page = await scripted.Client.ListSearchesAsync(
            cancellationToken: TestContext.Current.CancellationToken
        );

        Assert.Equal(expected, page.Total);
        Assert.Equal(expected, page.Page);
    }

    [Fact]
    public async Task QueryStringsAndBooleansDecodeLikeMissingOnWrongType()
    {
        var body =
            "{\"id\":\""
            + SearchId
            + "\",\"status\":\"success\",\"queries\":[{\"term\":5,\"status\":false,\"language_fallback\":\"yes\",\"region_fallback\":true,\"results\":{\"not\":\"a list\"}}]}";
        var search = await ReadSearch(body);

        var query = Assert.Single(search.Queries);
        Assert.Equal(string.Empty, query.Term);
        Assert.Equal(string.Empty, query.Status);
        Assert.Null(query.LanguageFallback);
        Assert.True(query.RegionFallback);
        Assert.Empty(query.Results);
    }

    [Fact]
    public async Task WrongTypedListItemElementsDecodeAsDefaultObjects()
    {
        var body =
            "{\"id\":\""
            + SearchId
            + "\",\"status\":\"success\",\"queries\":[5,null,{\"term\":\"t\",\"results\":[false,null]}]}";
        var search = await ReadSearch(body);

        Assert.Equal(3, search.Queries.Count);
        Assert.Equal(string.Empty, search.Queries[0].Term);
        Assert.Equal(string.Empty, search.Queries[1].Term);
        var results = search.Queries[2].Results;
        Assert.Equal(2, results.Count);
        Assert.Equal(string.Empty, results[0].Question);
        Assert.Equal(string.Empty, results[1].Question);
        Assert.Empty(results[0].Position);
    }

    [Fact]
    public async Task APageSummaryElementThatIsNotAnObjectHasNoId()
    {
        using var scripted = Create(List(Exchange("GET", "/search", 200, """{"results":[5]}""")));

        await Assert.ThrowsAsync<UnexpectedResponseException>(() =>
            scripted.Client.ListSearchesAsync(
                cancellationToken: TestContext.Current.CancellationToken
            )
        );
    }

    [Fact]
    public async Task ResultStringsListsAndBooleansDecodeLikeMissingOnWrongType()
    {
        var body =
            "{\"id\":\""
            + SearchId
            + "\",\"status\":\"success\",\"queries\":[{\"term\":\"t\",\"results\":[{\"question\":false,\"answer_excerpt\":5,\"answer_href\":{},\"answer_page_title\":[],\"ai_overview\":\"yes\",\"ai_overview_hrefs\":[\"a\",5,null],\"ai_overview_page_titles\":null,\"results\":{}}]}]}";
        var search = await ReadSearch(body);

        var result = Assert.Single(Assert.Single(search.Queries).Results);
        Assert.Equal(string.Empty, result.Question);
        Assert.Null(result.AnswerExcerpt);
        Assert.Null(result.AnswerHref);
        Assert.Null(result.AnswerPageTitle);
        Assert.False(result.AiOverview);
        Assert.Equal(["a", string.Empty, string.Empty], result.AiOverviewHrefs);
        Assert.Empty(result.AiOverviewPageTitles);
        Assert.Empty(result.Results);
    }

    [Theory]
    [MemberData(nameof(CoordinateValues))]
    public async Task CoordinatesDecodeOnlyWhenBothFieldsAreFiniteNumbers(
        string latitude,
        string longitude,
        bool present,
        double expectedLatitude,
        double expectedLongitude
    )
    {
        var body =
            "{\"id\":\""
            + SearchId
            + "\",\"latitude\":"
            + latitude
            + ",\"longitude\":"
            + longitude
            + "}";
        var search = await ReadSearch(body);

        if (!present)
        {
            Assert.Null(search.Coordinates);
            return;
        }

        Assert.NotNull(search.Coordinates);
        Assert.Equal(expectedLatitude, search.Coordinates!.Latitude);
        Assert.Equal(expectedLongitude, search.Coordinates.Longitude);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{"id":null}""")]
    [InlineData("""{"id":12345}""")]
    [InlineData("""{"id":true}""")]
    [InlineData("""{"id":[]}""")]
    [InlineData("""{"id":{}}""")]
    public async Task ATwoHundredWithoutAStringIdIsAnUnexpectedResponse(string body)
    {
        using var scripted = Create(List(Exchange("GET", Path, 200, body)));

        var error = await Assert.ThrowsAsync<UnexpectedResponseException>(() =>
            scripted.Client.GetSearchAsync(SearchId, TestContext.Current.CancellationToken)
        );

        Assert.Equal(200, error.StatusCode);
    }

    [Fact]
    public async Task AnEmptyStringIdIsAStringNotAMissingId()
    {
        var search = await ReadSearch("""{"id":""}""");

        Assert.Equal(string.Empty, search.Id);
    }
}
