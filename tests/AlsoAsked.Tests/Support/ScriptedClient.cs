using System;
using System.Globalization;
using System.Text.Json.Nodes;
using AlsoAsked.Internal.Configuration;
using AlsoAsked.Tests.Conformance;

namespace AlsoAsked.Tests.Support;

/// <summary>A client over the scenario runner's in-process transport, with inline scripted exchanges on virtual time.</summary>
internal sealed class ScriptedClient : IDisposable
{
    internal const string BasePath = "/s/inline/v1.1";

    internal const string ApiKey = "aa-sandbox-conformance0000000000000000000000000000";

    private ScriptedClient(AlsoAskedClient client, InProcessTransport transport, VirtualClock clock)
    {
        Client = client;
        Transport = transport;
        Clock = clock;
    }

    internal AlsoAskedClient Client { get; }

    internal InProcessTransport Transport { get; }

    internal VirtualClock Clock { get; }

    /// <summary>Creates a client whose requests are answered by the exchanges, a JSON array of scenario exchanges.</summary>
    /// <param name="exchanges">The exchanges, each with a <c>request</c> and a <c>reply</c>.</param>
    /// <param name="configure">Changes the client options.</param>
    /// <param name="random">The values the randomness seam returns, in order.</param>
    internal static ScriptedClient Create(
        string exchanges,
        Action<AlsoAskedClientOptions>? configure = null,
        params double[] random
    )
    {
        var scenario = JsonNode.Parse(
            $$"""{"clock":{"start":"2026-12-01T12:00:00Z"},"exchanges":{{exchanges}}}"""
        )!;
        var clock = new VirtualClock(Corpus.ParseTime("2026-12-01T12:00:00Z"), 0);
        var index = 0;
        var seams = new Seams
        {
            Now = () => clock.WallTime,
            Monotonic = () => clock.Mono,
            Sleep = clock.Sleep,
            Random = () => random.Length == 0 ? 0 : random[Math.Min(index++, random.Length - 1)],
        };
        var transport = new InProcessTransport(scenario, clock, BasePath, ApiKey, seams);
        seams.Transport = transport;
        var options = new AlsoAskedClientOptions
        {
            BaseUrl = new Uri("http://127.0.0.1" + BasePath),
            Environment = ApiEnvironment.Sandbox,
        };
        configure?.Invoke(options);
        return new ScriptedClient(new AlsoAskedClient(ApiKey, options, seams), transport, clock);
    }

    /// <summary>An exchange that answers a request of a method and path with a JSON body.</summary>
    internal static string Exchange(
        string method,
        string path,
        int status,
        string? json = null,
        string headers = "",
        string? fault = null,
        double? delayHeaders = null
    ) =>
        "{\"id\":\"x\",\"request\":{\"method\":\""
        + method
        + "\",\"path\":\""
        + path
        + "\"},\"reply\":{\"status\":"
        + status
        + ",\"headers\":[[\"Content-Type\",\"application/json\"]"
        + headers
        + "]"
        + (json is null ? string.Empty : ",\"body\":{\"json\":" + json + "}")
        + (fault is null ? string.Empty : ",\"fault\":\"" + fault + "\"")
        + (
            delayHeaders is null
                ? string.Empty
                : ",\"delayHeaders\":" + delayHeaders.Value.ToString(CultureInfo.InvariantCulture)
        )
        + "}}";

    internal static string List(params string[] exchanges) =>
        "[" + string.Join(",", exchanges) + "]";

    public void Dispose() => Client.Dispose();
}
