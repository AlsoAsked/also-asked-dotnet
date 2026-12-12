using System;
using System.Linq;
using AlsoAsked.Tests.Support;

namespace AlsoAsked.Tests.Conformance;

/// <summary>The passes this run covers, whether the socket pass ran, and whether Python is there for the mock server.</summary>
internal static class ConformanceFixture
{
    /// <summary>Gets the passes this run covers, from <c>ALSOASKED_PASSES</c> (default both).</summary>
    internal static string[] Passes { get; } =
        (Environment.GetEnvironmentVariable("ALSOASKED_PASSES") ?? "in-process,socket")
            .Split(',')
            .Select(pass => pass.Trim())
            .Where(pass => pass.Length > 0)
            .ToArray();

    internal static bool SocketWanted => Array.Exists(Passes, pass => pass is "socket" or "wire");

    internal static bool InProcessWanted => Array.Exists(Passes, pass => pass == "in-process");

    internal static bool SocketRan => MockServerHost.Started;

    internal static bool PythonAvailable() => ProcessLaunch.Python is not null;

    internal static System.Threading.Tasks.Task<MockServer> ServerAsync() =>
        MockServerHost.GetAsync();
}
