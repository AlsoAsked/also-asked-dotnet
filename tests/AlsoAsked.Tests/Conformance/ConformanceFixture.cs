using System;
using System.Diagnostics;

namespace AlsoAsked.Tests.Conformance;

/// <summary>The passes this run covers, whether the socket pass ran, and whether python3 is there for the mock server.</summary>
internal static class ConformanceFixture
{
    /// <summary>Gets the passes this run covers, from <c>ALSOASKED_PASSES</c> (default both).</summary>
    internal static string[] Passes { get; } =
        (Environment.GetEnvironmentVariable("ALSOASKED_PASSES") ?? "in-process,socket").Split(
            ',',
            StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries
        );

    internal static bool SocketWanted => Array.Exists(Passes, pass => pass is "socket" or "wire");

    internal static bool InProcessWanted => Array.Exists(Passes, pass => pass == "in-process");

    internal static bool SocketRan => MockServerHost.Started;

    internal static bool PythonAvailable()
    {
        try
        {
            using var process = Process.Start(
                new ProcessStartInfo("python3", "--version")
                {
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                }
            );
            process!.WaitForExit();
            return process.ExitCode == 0;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return false;
        }
    }

    internal static System.Threading.Tasks.Task<MockServer> ServerAsync() =>
        MockServerHost.GetAsync();
}
