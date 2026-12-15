using System;
using AlsoAsked.Tests.Support;
using Xunit;

namespace AlsoAsked.Tests;

/// <summary>Configuration checks the fixed constants can't reach.</summary>
public sealed class ConfigurationTests
{
    [Fact]
    public void AnUnknownEnvironmentIsAConfigurationError()
    {
        var error = Assert.Throws<ConfigurationException>(() =>
            new AlsoAskedClient(
                TestClients.ApiKey,
                new AlsoAskedClientOptions { Environment = "staging" }
            )
        );

        Assert.Contains("Environment must be", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ARelativeBaseUrlIsAConfigurationError()
    {
        var error = Assert.Throws<ConfigurationException>(() =>
            new AlsoAskedClient(
                TestClients.ApiKey,
                new AlsoAskedClientOptions { BaseUrl = new Uri("v1.1", UriKind.Relative) }
            )
        );

        Assert.Contains("absolute https URL", error.Message, StringComparison.Ordinal);
    }
}
