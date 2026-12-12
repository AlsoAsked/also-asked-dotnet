using System;
using System.Threading;
using System.Threading.Tasks;

namespace AlsoAsked.Tests.Conformance;

/// <summary>Starts the mock server once for the whole test run, on first use, and stops it when the process exits.</summary>
internal static class MockServerHost
{
    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static MockServer? server;

    internal static bool Started => server is not null;

    internal static async Task<MockServer> GetAsync()
    {
        await Gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (server is null)
            {
                var started = new MockServer();
                await started.StartAsync().ConfigureAwait(false);
                AppDomain.CurrentDomain.ProcessExit += (_, _) => started.Dispose();
                server = started;
            }

            return server;
        }
        finally
        {
            Gate.Release();
        }
    }
}
