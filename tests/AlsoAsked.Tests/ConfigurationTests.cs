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

    [Theory]
    [InlineData("")]
    [InlineData("aa-sandbox-key with space")]
    [InlineData("aa-sandbox-key\n")]
    [InlineData("aa-sandbox-key\u00e9")]
    public void AnUnusableApiKeyIsAConfigurationError(string key)
    {
        Assert.Throws<ConfigurationException>(() => new AlsoAskedClient(key));
    }

    [Fact]
    public void AKeyWithoutAnEnvironmentOrBaseUrlIsAConfigurationError()
    {
        var error = Assert.Throws<ConfigurationException>(() =>
            new AlsoAskedClient("custom-prefix-key")
        );

        Assert.Contains("prefix", error.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void AnEnvironmentMismatchIsAConfigurationError()
    {
        var error = Assert.Throws<ConfigurationException>(() =>
            new AlsoAskedClient(
                "aa-live-" + new string('x', 32),
                new AlsoAskedClientOptions { Environment = ApiEnvironment.Sandbox }
            )
        );

        Assert.Contains("live, not sandbox", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("bad\nsuffix")]
    [InlineData("bad\rsuffix")]
    [InlineData("bad\u00e9suffix")]
    public void ANonPrintableSuffixIsAConfigurationError(string suffix)
    {
        Assert.Throws<ConfigurationException>(() =>
            new AlsoAskedClient(
                TestClients.ApiKey,
                new AlsoAskedClientOptions { UserAgentSuffix = suffix }
            )
        );
    }

    [Fact]
    public void NonPositiveTimeoutsAndNegativeCountsAreConfigurationErrors()
    {
        Assert.Throws<ConfigurationException>(() =>
            new AlsoAskedClient(
                TestClients.ApiKey,
                new AlsoAskedClientOptions { RequestTimeout = TimeSpan.Zero }
            )
        );
        Assert.Throws<ConfigurationException>(() =>
            new AlsoAskedClient(
                TestClients.ApiKey,
                new AlsoAskedClientOptions { RequestTimeout = TimeSpan.FromSeconds(-1) }
            )
        );
        Assert.Throws<ConfigurationException>(() =>
            new AlsoAskedClient(
                TestClients.ApiKey,
                new AlsoAskedClientOptions { MaxRetryWait = TimeSpan.FromSeconds(-1) }
            )
        );
        Assert.Throws<ConfigurationException>(() =>
            new AlsoAskedClient(TestClients.ApiKey, new AlsoAskedClientOptions { MaxRetries = -1 })
        );
    }

    [Theory]
    [InlineData("http://localhost/v1.1", true)]
    [InlineData("http://127.0.0.1/v1.1", true)]
    [InlineData("http://127.1.2.3/v1.1", true)]
    [InlineData("http://[::1]/v1.1", true)]
    [InlineData("http://example.test/v1.1", false)]
    [InlineData("http://0.0.0.0/v1.1", false)]
    [InlineData("http://127.1/v1.1", false)]
    [InlineData("http://[::ffff:127.0.0.1]/v1.1", false)]
    public void PlainHttpIsAllowedOnlyToALoopbackHost(string written, bool accepted)
    {
        if (accepted)
        {
            using var client = new AlsoAskedClient(
                TestClients.ApiKey,
                new AlsoAskedClientOptions
                {
                    BaseUrl = new Uri(written),
                    Environment = ApiEnvironment.Sandbox,
                }
            );
            Assert.Equal(ApiEnvironment.Sandbox, client.Environment);
        }
        else
        {
            Assert.Throws<ConfigurationException>(() =>
                new AlsoAskedClient(
                    TestClients.ApiKey,
                    new AlsoAskedClientOptions
                    {
                        BaseUrl = new Uri(written),
                        Environment = ApiEnvironment.Sandbox,
                    }
                )
            );
        }
    }

    [Theory]
    [InlineData("https://api.example.test:/v1.1")]
    [InlineData("https://api.example.test:0/v1.1")]
    public void AnEmptyOrOutOfRangePortIsAConfigurationError(string written)
    {
        Assert.Throws<ConfigurationException>(() =>
            new AlsoAskedClient(
                TestClients.ApiKey,
                new AlsoAskedClientOptions
                {
                    BaseUrl = new Uri(written),
                    Environment = ApiEnvironment.Sandbox,
                }
            )
        );
    }
}
