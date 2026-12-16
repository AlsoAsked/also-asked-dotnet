using System;
using System.Linq;
using System.Threading.Tasks;
using AlsoAsked.Tests.Conformance;
using Xunit;

namespace AlsoAsked.Tests.Support;

/// <summary>A scenario session on the conformance mock server, for tests that drive a real client against it.</summary>
internal sealed class MockSession
{
    internal const string SandboxKey = "aa-sandbox-conformance0000000000000000000000000000";

    private readonly MockServer server;

    private MockSession(MockServer server, string id, string baseUrl)
    {
        this.server = server;
        Id = id;
        BaseUrl = new Uri(baseUrl);
    }

    internal string Id { get; }

    internal Uri BaseUrl { get; }

    /// <summary>Opens a session, or skips the test when the fixtures or python3 are missing.</summary>
    internal static async Task<MockSession> OpenAsync(
        string scenario,
        string? caseName,
        double timeScale = 1
    )
    {
        Assert.SkipUnless(
            Corpus.Present,
            "The conformance directory is empty; run `git submodule update --init`."
        );
        Assert.SkipUnless(
            ConformanceFixture.PythonAvailable(),
            "python3 isn't available, and the mock server needs it."
        );
        var host = await MockServerHost.GetAsync();
        var created = await host.CreateSessionAsync(scenario, caseName, timeScale);
        return new MockSession(host, created.At("id").Str()!, created.At("baseUrl").Str()!);
    }

    internal AlsoAskedClientOptions Options(int maxRetries = 0) =>
        new()
        {
            Environment = ApiEnvironment.Sandbox,
            BaseUrl = BaseUrl,
            MaxRetries = maxRetries,
        };

    /// <summary>Asserts that the server saw every scripted request as expected.</summary>
    internal async Task AssertPassedAsync()
    {
        var verdict = await server.VerdictAsync(Id);
        Assert.Empty(verdict.At("failures").Strings());
        Assert.Empty(verdict.At("unconsumed").Items());
        Assert.Empty(ScenarioRunner.UnverifiedChecks(verdict));
        Assert.True(verdict.At("requests").Items().Any());
    }
}
