using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using AlsoAsked.Tests.Support;
using Xunit;

namespace AlsoAsked.Tests;

/// <summary>The client the SDK creates opens more than the two connections per server .NET Framework allows by default.</summary>
public sealed class ConnectionLimitTests
{
    private const int Requests = 5;

    [Fact]
    public async Task SlowRequestsAtTheSameTimeDontWaitForOneAnother()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var accepted = new List<TcpClient>();
        try
        {
            var port = ((IPEndPoint)listener.LocalEndpoint).Port;
            var options = new AlsoAskedClientOptions
            {
                BaseUrl = new Uri($"http://127.0.0.1:{port}/v1.1"),
                MaxRetries = 0,
                RequestTimeout = TimeSpan.FromSeconds(10),
            };
            using var client = new AlsoAskedClient(TestClients.ApiKey, options);
            using var cancel = new CancellationTokenSource();
            var calls = Enumerable
                .Range(0, Requests)
                .Select(_ => client.GetAccountAsync(cancel.Token))
                .ToList();

            var deadline = DateTime.UtcNow.AddSeconds(5);
            while (accepted.Count < Requests && DateTime.UtcNow < deadline)
            {
                if (listener.Pending())
                {
                    accepted.Add(await listener.AcceptTcpClientAsync().ConfigureAwait(false));
                }
                else
                {
                    await Task.Delay(20).ConfigureAwait(false);
                }
            }

            Assert.Equal(Requests, accepted.Count);
            cancel.Cancel();
            foreach (var call in calls)
            {
                await Assert.ThrowsAnyAsync<Exception>(() => call).ConfigureAwait(false);
            }
        }
        finally
        {
            foreach (var connection in accepted)
            {
                connection.Dispose();
            }

            listener.Stop();
        }
    }
}
