using System.Collections.Generic;
using AlsoAsked.Internal.Http;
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
}
