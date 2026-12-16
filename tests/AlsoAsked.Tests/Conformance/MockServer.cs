using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using AlsoAsked.Tests.Support;

namespace AlsoAsked.Tests.Conformance;

/// <summary>Starts the conformance mock server for the socket pass and talks to its control routes.</summary>
internal sealed class MockServer : IDisposable
{
    private readonly HttpClient control = new() { Timeout = TimeSpan.FromSeconds(15) };
    private string? directory;
    private Process? process;

    internal string BaseUrl { get; private set; } = string.Empty;

    /// <summary>Starts the server on a free loopback port; it needs Python 3.11 or later.</summary>
    internal async Task StartAsync()
    {
        directory = Path.Combine(AppContext.BaseDirectory, "mock-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var portFile = Path.Combine(directory, "port");
        var python = ProcessLaunch.Python
            ?? throw new InvalidOperationException("Python 3 isn't on the path.");
        var info = ProcessLaunch.Info(
            python,
            [
                "-I",
                "-S",
                Path.Combine(Corpus.ConformanceDir, "mock", "server.py"),
                "--port",
                "0",
                "--port-file",
                portFile,
            ]
        );

        process = Process.Start(info)
            ?? throw new InvalidOperationException("the mock server didn't start.");
        for (var attempt = 0; attempt < 750; attempt++)
        {
            if (ReadPort(portFile) is { } port)
            {
                BaseUrl = $"http://127.0.0.1:{port}";
                // The proxy case reads HTTPS_PROXY, which .NET takes once per process, before its first request. If an
                // earlier test in the process sent one, the case's recorded count is 0; the scenario only records it.
                Environment.SetEnvironmentVariable("HTTPS_PROXY", BaseUrl);
                Environment.SetEnvironmentVariable("https_proxy", BaseUrl);
                return;
            }

            if (process.HasExited)
            {
                break;
            }

            await Task.Delay(20).ConfigureAwait(false);
        }

        Dispose();
        throw new InvalidOperationException("the mock server didn't write its port");
    }

    // The server may still hold the port file open when it first appears, which Windows refuses to read.
    private static string? ReadPort(string portFile)
    {
        try
        {
            return
                File.Exists(portFile) && File.ReadAllText(portFile).Trim() is { Length: > 0 } port
                ? port
                : null;
        }
        catch (IOException)
        {
            return null;
        }
    }

    private async Task<JsonNode> RequestAsync(HttpMethod method, string path, JsonNode? body = null)
    {
        using var request = new HttpRequestMessage(method, BaseUrl + path);
        if (body is not null)
        {
            request.Content = new StringContent(
                body.ToJsonString(),
                Encoding.UTF8,
                "application/json"
            );
        }

        using var response = await control.SendAsync(request).ConfigureAwait(false);
        var text = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
        return JsonNode.Parse(text)!;
    }

    internal Task<JsonNode> CreateSessionAsync(
        string scenario,
        string? caseName,
        double timeScale
    ) =>
        RequestAsync(
            HttpMethod.Post,
            "/_mock/sessions",
            new JsonObject
            {
                ["scenario"] = scenario,
                ["case"] = caseName,
                ["timeScale"] = timeScale,
            }
        );

    internal Task<JsonNode> VerdictAsync(string id) =>
        RequestAsync(HttpMethod.Get, "/_mock/sessions/" + id);

    internal Task<JsonNode> ConnectsAsync(bool clear) =>
        RequestAsync(clear ? HttpMethod.Delete : HttpMethod.Get, "/_mock/connects");

    internal async Task<string> ClosedPortAsync()
    {
        var body = await RequestAsync(HttpMethod.Get, "/_mock/closed-port").ConfigureAwait(false);
        return (body.At("baseUrl") ?? body.At("url")).Str()!;
    }

    /// <summary>The mock server's checks it could not perform, less the two documented allowances.</summary>
    internal static List<string> UnverifiedChecks(JsonNode verdict) =>
        verdict
            .At("unchecked")
            .Strings()
            .Where(item =>
                !(
                    item.Contains("the reset comes before it is read", StringComparison.Ordinal)
                    || item.Contains("(checked in process)", StringComparison.Ordinal)
                )
            )
            .ToList();

    public void Dispose()
    {
        control.Dispose();
        try
        {
            if (process is { HasExited: false })
            {
#if ALSOASKED_NET481
                process.Kill();
#else
                process.Kill(entireProcessTree: true);
#endif
                process.WaitForExit(5000);
            }
        }
        catch (InvalidOperationException)
        {
            // The process ended on its own.
        }

        process?.Dispose();
        if (directory is not null && Directory.Exists(directory))
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}
