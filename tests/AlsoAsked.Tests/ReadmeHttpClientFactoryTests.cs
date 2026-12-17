using System;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using AlsoAsked.Tests.Support;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AlsoAsked.Tests;

/// <summary>The README's pooled <c>IHttpClientFactory</c> pipeline against a server that redirects to another host.</summary>
public sealed class ReadmeHttpClientFactoryTests
{
    private const string SearchId = "k3N8y7xBDvJMlXgY6JpzKr14jGZamoQg";

    // A server that answers every request with the given raw response and counts the connections it gets.
    private sealed class RawServer : IDisposable
    {
        private readonly TcpListener listener = new(IPAddress.Loopback, 0);
        private readonly Task loop;
        private int connections;

        internal RawServer(Func<string> response)
        {
            listener.Start();
            loop = Task.Run(async () =>
            {
                while (true)
                {
                    TcpClient connection;
                    try
                    {
                        connection = await listener.AcceptTcpClientAsync().ConfigureAwait(false);
                    }
                    catch (Exception error)
                        when (error is ObjectDisposedException or SocketException)
                    {
                        return;
                    }

                    Interlocked.Increment(ref connections);
                    using (connection)
                    {
                        var stream = connection.GetStream();
                        var buffer = new byte[4096];
                        _ = await stream.ReadAsync(buffer, 0, buffer.Length).ConfigureAwait(false);
                        var bytes = Encoding.ASCII.GetBytes(response());
                        await stream.WriteAsync(bytes, 0, bytes.Length).ConfigureAwait(false);
                    }
                }
            });
        }

        internal int Port => ((IPEndPoint)listener.LocalEndpoint).Port;

        internal int Connections => Volatile.Read(ref connections);

        public void Dispose()
        {
            listener.Stop();
            loop.Wait(TimeSpan.FromSeconds(5));
        }
    }

    [Fact]
    public async Task A302ToAnotherHostIsAnUnexpectedResponseAndTheOtherHostGetsNothing()
    {
        using var other = new RawServer(() =>
            "HTTP/1.1 200 OK\r\nContent-Length: 2\r\nConnection: close\r\n\r\n{}"
        );
        using var api = new RawServer(() =>
            $"HTTP/1.1 302 Found\r\nLocation: http://localhost:{other.Port}/landing\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"
        );
        var services = new ServiceCollection();
        // The README's pipeline: no timeout on the client, no redirects in the handler, a handler that lives on.
        services
            .AddHttpClient("alsoasked")
            .ConfigureHttpClient(http => http.Timeout = Timeout.InfiniteTimeSpan)
            .ConfigurePrimaryHttpMessageHandler(HttpHandlers.NoRedirect)
            .SetHandlerLifetime(Timeout.InfiniteTimeSpan);
        using var provider = services.BuildServiceProvider();
        var http = provider.GetRequiredService<IHttpClientFactory>().CreateClient("alsoasked");
        var client = new AlsoAskedClient(
            TestClients.ApiKey,
            new AlsoAskedClientOptions
            {
                BaseUrl = new Uri($"http://127.0.0.1:{api.Port}/v1.1"),
                Environment = ApiEnvironment.Sandbox,
                HttpClient = http,
                MaxRetries = 0,
            }
        );

        var error = await Assert.ThrowsAsync<UnexpectedResponseException>(() =>
            client.GetSearchAsync(
                SearchId,
                cancellationToken: TestContext.Current.CancellationToken
            )
        );

        // A followed redirect would have reached the other host before the call returned, so no wait is needed.
        Assert.Equal(1, api.Connections);
        Assert.Equal(0, other.Connections);
        Assert.Contains(
            $"http://localhost:{other.Port}/landing",
            error.Location,
            StringComparison.Ordinal
        );
        Assert.DoesNotContain(TestClients.ApiKey, error.ToString(), StringComparison.Ordinal);
    }
}
