using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using System.Threading.Tasks;
using AlsoAsked.Testing;

namespace AlsoAsked.Tools.MemoryBudget;

/// <summary>
/// Decodes a generated search body through one public path in this process and prints its peak working set and time
/// as one JSON line. <c>tools/memory_budget.py</c> runs it once per mode, each in a fresh process, so the peak is the
/// decode's own. Modes: <c>sign &lt;file&gt;</c> prints the timestamp and signature that
/// <see cref="WebhookSigner"/> gives the body; <c>webhook &lt;file&gt; &lt;terms&gt; &lt;timestamp&gt; &lt;signature&gt;</c>
/// verifies it with <see cref="Webhooks.VerifyAsync(Stream, IEnumerable{KeyValuePair{string, string}}, string, long, System.Threading.CancellationToken)"/>;
/// <c>http &lt;file&gt; &lt;terms&gt;</c> serves it from a loopback <see cref="HttpListener"/> to
/// <see cref="AlsoAskedClient.GetSearchAsync"/>.
/// </summary>
internal static class Program
{
    private const string SearchId = "9J1VrsN0ku2E6xW8M5Xh3zylpfZgIcba";

    private static readonly string SigningKey = new('0', 96);

    private static async Task<int> Main(string[] args)
    {
        try
        {
            return args switch
            {
                ["sign", var file] => await SignAsync(file),
                ["webhook", var file, var terms, var timestamp, var signature] =>
                    await WebhookAsync(file, terms, timestamp, signature),
                ["http", var file, var terms] => await HttpAsync(file, terms),
                _ => Usage(),
            };
        }
        catch (Exception error)
        {
            await Console.Error.WriteLineAsync(error.ToString());
            return 1;
        }
    }

    private static int Usage()
    {
        Console.Error.WriteLine(
            "usage: MemoryBudget sign <file> | webhook <file> <terms> <timestamp> <signature> | http <file> <terms>"
        );
        return 2;
    }

    private static async Task<int> SignAsync(string file)
    {
        var body = await File.ReadAllBytesAsync(file);
        var headers = WebhookSigner.SignWebhookForTesting(body, SigningKey, DateTimeOffset.UtcNow);
        Console.WriteLine(
            string.Join(
                ' ',
                headers["x-alsoasked-timestamp"][0],
                headers["x-alsoasked-signature"][0]
            )
        );
        return 0;
    }

    private static async Task<int> WebhookAsync(
        string file,
        string terms,
        string timestamp,
        string signature
    )
    {
        var headers = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["X-AlsoAsked-Timestamp"] = timestamp,
            ["X-AlsoAsked-Signature"] = signature,
        };
        await using var stream = new FileStream(
            file,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            81_920,
            useAsync: true
        );
        var watch = Stopwatch.StartNew();
        var webhook = await Webhooks.VerifyAsync(stream, headers, SigningKey);
        watch.Stop();
        return Report("webhook", stream.Length, terms, webhook.Search.Queries.Count, watch.Elapsed);
    }

    private static async Task<int> HttpAsync(string file, string terms)
    {
        var port = FreePort();
        var prefix = $"http://127.0.0.1:{port.ToString(CultureInfo.InvariantCulture)}/";
        var ready = new TaskCompletionSource();
        var serving = ServeAsync(prefix, file, ready);
        await ready.Task;
        using var client = new AlsoAskedClient(
            "aa-sandbox-conformance0000000000000000000000000000",
            new AlsoAskedClientOptions
            {
                BaseUrl = new Uri(prefix + "v1.1"),
                Environment = ApiEnvironment.Sandbox,
                MaxRetries = 0,
            }
        );
        var length = new FileInfo(file).Length;
        var watch = Stopwatch.StartNew();
        var search = await client.GetSearchAsync(SearchId);
        watch.Stop();
        await serving;
        return Report("http", length, terms, search.Queries.Count, watch.Elapsed);
    }

    private static async Task ServeAsync(string prefix, string file, TaskCompletionSource ready)
    {
        using var listener = new HttpListener();
        listener.Prefixes.Add(prefix);
        listener.Start();
        ready.SetResult();
        var context = await listener.GetContextAsync();
        await using var stream = new FileStream(
            file,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            81_920,
            useAsync: true
        );
        context.Response.StatusCode = 200;
        context.Response.ContentType = "application/json";
        context.Response.ContentLength64 = stream.Length;
        await stream.CopyToAsync(context.Response.OutputStream);
        context.Response.Close();
    }

    private static int FreePort()
    {
        using var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        return ((IPEndPoint)probe.LocalEndpoint).Port;
    }

    private static int Report(string mode, long bytes, string terms, int decoded, TimeSpan elapsed)
    {
        if (decoded != int.Parse(terms, CultureInfo.InvariantCulture))
        {
            Console.Error.WriteLine($"{mode}: decoded {decoded} queries, expected {terms}");
            return 1;
        }

        using var process = Process.GetCurrentProcess();
        Console.WriteLine(
            JsonSerializer.Serialize(
                new Dictionary<string, object>(StringComparer.Ordinal)
                {
                    ["mode"] = mode,
                    ["bodyMegabytes"] = Math.Round(bytes / 1_048_576d, 1),
                    ["queries"] = decoded,
                    ["peakWorkingSetMegabytes"] = Math.Round(
                        process.PeakWorkingSet64 / 1_048_576d,
                        1
                    ),
                    ["elapsedSeconds"] = Math.Round(elapsed.TotalSeconds, 2),
                }
            )
        );
        return 0;
    }
}
