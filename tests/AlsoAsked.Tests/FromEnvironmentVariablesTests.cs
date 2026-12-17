using System;
using System.Collections.Generic;
using AlsoAsked.Internal.Configuration;
using AlsoAsked.Tests.Support;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace AlsoAsked.Tests;

/// <summary><see cref="AlsoAskedClient.FromEnvironmentVariables(AlsoAskedClientOptions?)"/> with a fake environment reader.</summary>
[Collection("ProcessEnvironment")]
public sealed class FromEnvironmentVariablesTests
{
    private const string Key = "aa-sandbox-ENVKEYMARKER0000000000000000000000000";

    private static AlsoAskedClient Create(
        Dictionary<string, string?> environment,
        AlsoAskedClientOptions? options = null,
        Action<ClientConfig>? observe = null
    )
    {
        var seams = new Seams { Probe = observe is null ? null : new ConfigProbe(observe) };
        return AlsoAskedClient.FromEnvironmentVariables(options, seams, name =>
            environment.GetValueOrDefault(name)
        );
    }

    [Fact]
    public void TheKeyComesFromTheEnvironment()
    {
        ClientConfig? seen = null;
        var client = Create(new() { ["ALSOASKED_API_KEY"] = Key }, observe: config =>
            seen = config
        );

        Assert.Equal(ApiEnvironment.Sandbox, client.Environment);
        Assert.Equal("https://sandbox.alsoaskedapi.com/v1.1", seen!.BaseUrl);
        Assert.Equal(Key, seen.ApiKey);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void AMissingOrEmptyKeyIsAConfigurationError(string? key)
    {
        var error = Assert.Throws<ConfigurationException>(() =>
            Create(new() { ["ALSOASKED_API_KEY"] = key })
        );

        Assert.Contains("ALSOASKED_API_KEY", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void TheBaseUrlComesFromTheEnvironmentAndTheOptionWins()
    {
        ClientConfig? seen = null;
        var environment = new Dictionary<string, string?>
        {
            ["ALSOASKED_API_KEY"] = Key,
            ["ALSOASKED_BASE_URL"] = "https://env.example.test/v1.1",
        };

        var fromEnvironment = Create(environment, observe: config => seen = config);
        Assert.Equal("https://env.example.test/v1.1", seen!.BaseUrl);

        var fromOption = Create(
            environment,
            new AlsoAskedClientOptions { BaseUrl = new Uri("https://option.example.test/v1.1") },
            config => seen = config
        );
        Assert.Equal("https://option.example.test/v1.1", seen.BaseUrl);
    }

    [Fact]
    public void AnEmptyBaseUrlIsTheDefault()
    {
        ClientConfig? seen = null;

        var client = Create(
            new() { ["ALSOASKED_API_KEY"] = Key, ["ALSOASKED_BASE_URL"] = string.Empty },
            observe: config => seen = config
        );

        Assert.Equal("https://sandbox.alsoaskedapi.com/v1.1", seen!.BaseUrl);
    }

    [Fact]
    public void ABaseUrlThatIsNotAUrlIsAConfigurationErrorThatDoesNotQuoteTheKey()
    {
        var error = Assert.Throws<ConfigurationException>(() =>
            Create(new() { ["ALSOASKED_API_KEY"] = Key, ["ALSOASKED_BASE_URL"] = "not a url" })
        );

        Assert.DoesNotContain(Key, error.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void TheOptionsAreKeptAndTheCallersObjectIsNotChanged()
    {
        var options = new AlsoAskedClientOptions { MaxRetries = 5, UserAgentSuffix = "tests/1.0" };
        ClientConfig? seen = null;
        var environment = new Dictionary<string, string?>
        {
            ["ALSOASKED_API_KEY"] = Key,
            ["ALSOASKED_BASE_URL"] = "https://env.example.test/v1.1",
        };

        var client = Create(environment, options, config => seen = config);

        Assert.Equal(5, seen!.MaxRetries);
        Assert.EndsWith("tests/1.0", seen.UserAgent, StringComparison.Ordinal);
        Assert.Null(options.BaseUrl);
    }

    [Fact]
    public void TheLoggerSurvivesTheEnvironmentBaseUrlCopy()
    {
        ILogger logger = NullLogger.Instance;
        var options = new AlsoAskedClientOptions { Logger = logger };
        ClientConfig? seen = null;
        var environment = new Dictionary<string, string?>
        {
            ["ALSOASKED_API_KEY"] = Key,
            ["ALSOASKED_BASE_URL"] = "https://env.example.test/v1.1",
        };

        var client = Create(environment, options, config => seen = config);

        Assert.Same(logger, seen!.Logger);
    }

    [Fact]
    public void ThePublicFormReadsTheProcessEnvironment()
    {
        var before = Environment.GetEnvironmentVariable("ALSOASKED_API_KEY");
        var beforeBaseUrl = Environment.GetEnvironmentVariable("ALSOASKED_BASE_URL");
        try
        {
            Environment.SetEnvironmentVariable("ALSOASKED_API_KEY", null);
            Environment.SetEnvironmentVariable("ALSOASKED_BASE_URL", null);
            Assert.Throws<ConfigurationException>(() => AlsoAskedClient.FromEnvironmentVariables());
            Environment.SetEnvironmentVariable("ALSOASKED_API_KEY", Key);
            var client = AlsoAskedClient.FromEnvironmentVariables();
            Assert.Equal(ApiEnvironment.Sandbox, client.Environment);
        }
        finally
        {
            Environment.SetEnvironmentVariable("ALSOASKED_API_KEY", before);
            Environment.SetEnvironmentVariable("ALSOASKED_BASE_URL", beforeBaseUrl);
        }
    }
}
