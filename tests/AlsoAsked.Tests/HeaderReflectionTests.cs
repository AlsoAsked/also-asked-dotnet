using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;
using AlsoAsked.Internal.Http;
using AlsoAsked.Tests.Support;
using Xunit;

namespace AlsoAsked.Tests;

/// <summary>The reflection read of <c>HttpHeaders.NonValidated</c> on the netstandard2.0 build, and its fallback.</summary>
public sealed class HeaderReflectionTests
{
    [Fact]
    public void ACollectionOfKeyValueItemsIsRead()
    {
        var pairs = new List<KeyValuePair<string, string>>();
        object collection = new[]
        {
            new KeyValuePair<string, string[]>("Retry-After", ["Fri, 01 Jan"]),
        };

        Assert.True(HttpClientTransport.TryAddNonValidated(collection, pairs));

        Assert.Equal("Retry-After", Assert.Single(pairs).Key);
    }

    [Fact]
    public void EachValueOfARepeatedHeaderIsItsOwnPair()
    {
        var pairs = new List<KeyValuePair<string, string>>();
        object collection = new[]
        {
            new KeyValuePair<string, string[]>("X-Request-Id", ["req_1", "req_2"]),
            new KeyValuePair<string, string[]>("CF-Ray", ["8f00000000000001-LHR"]),
        };

        Assert.True(HttpClientTransport.TryAddNonValidated(collection, pairs));

        Assert.Equal(
            [
                new("X-Request-Id", "req_1"),
                new("X-Request-Id", "req_2"),
                new KeyValuePair<string, string>("CF-Ray", "8f00000000000001-LHR"),
            ],
            pairs
        );
    }

    [Fact]
    public void AValueThatIsNotAListOfStringsIsReadAsText()
    {
        var pairs = new List<KeyValuePair<string, string>>();
        object collection = new[]
        {
            new KeyValuePair<string, object?>("Retry-After", 30),
            new KeyValuePair<string, object?>("Date", null),
        };

        Assert.True(HttpClientTransport.TryAddNonValidated(collection, pairs));

        Assert.Equal(
            [new("Retry-After", "30"), new KeyValuePair<string, string>("Date", string.Empty)],
            pairs
        );
    }

    [Fact]
    public void AnItemTypeWithoutKeyAndValueLeavesTheCallerToTheParsedValues()
    {
        var pairs = new List<KeyValuePair<string, string>>();
        object collection = new[] { new { Name = "Retry-After", Text = "30" } };

        Assert.False(HttpClientTransport.TryAddNonValidated(collection, pairs));

        Assert.Empty(pairs);
    }

    [Fact]
    public void ANullOrForeignValueIsNotRead()
    {
        var pairs = new List<KeyValuePair<string, string>>();

        Assert.False(HttpClientTransport.TryAddNonValidated(null, pairs));
        Assert.False(HttpClientTransport.TryAddNonValidated(42, pairs));
        Assert.Empty(pairs);
    }

    [Fact]
    public void AnItemWhoseKeyIsNotTextIsNotRead()
    {
        var pairs = new List<KeyValuePair<string, string>>();
        object collection = new[] { new KeyValuePair<int, string>(1, "x") };

        Assert.False(HttpClientTransport.TryAddNonValidated(collection, pairs));
    }

    [Fact]
    public async Task ARealResponseWithRepeatedHeadersUsesTheRawPairs()
    {
        var response = new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new ByteArrayContent("{}"u8.ToArray()),
        };
        response.Headers.TryAddWithoutValidation("X-Request-Id", "req_1");
        response.Headers.TryAddWithoutValidation("X-Request-Id", "req_2");
        using var handler = new StubHandler(_ => response);
        using var http = new HttpClient(handler, disposeHandler: false);
        var transport = new HttpClientTransport(http);
        using var reply = await transport.SendAsync(
            new TransportRequest(
                HttpMethod.Get,
                new System.Uri("https://api.example.test/v1.1/account"),
                [],
                null
            ),
            5_000,
            TestContext.Current.CancellationToken
        );

        var ids = new List<string>();
        foreach (var pair in reply.Headers)
        {
            if (string.Equals(pair.Key, "X-Request-Id", StringComparison.OrdinalIgnoreCase))
            {
                ids.Add(pair.Value);
            }
        }

#if ALSOASKED_NET481
        Assert.Equal("req_1, req_2", Assert.Single(ids));
#else
        Assert.Collection(ids, id => Assert.Equal("req_1", id), id => Assert.Equal("req_2", id));
#endif
    }

    [Fact]
    public void TheParsedHeaderFallbackJoinsRepeatedValues()
    {
        var response = new HttpResponseMessage(HttpStatusCode.OK);
        response.Headers.TryAddWithoutValidation("X-Request-Id", "req_1");
        response.Headers.TryAddWithoutValidation("X-Request-Id", "req_2");
        var pairs = new List<KeyValuePair<string, string>>();

        HttpClientTransport.AddParsedHeaders(pairs, response.Headers);

        var pair = Assert.Single(pairs);
        Assert.Equal("X-Request-Id", pair.Key, ignoreCase: true);
        Assert.Equal("req_1, req_2", pair.Value);
    }
}
