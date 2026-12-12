using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text;

namespace AlsoAsked.Tests.Support;

/// <summary>Starts child processes the same way on Linux and on Windows, where there is no <c>ProcessStartInfo.ArgumentList</c> on .NET Framework.</summary>
internal static class ProcessLaunch
{
    private static readonly Lazy<string?> PythonCommand = new(FindPython);

    /// <summary>Gets the Python 3 command (python3, or python where that is what the setup action installs), or null.</summary>
    internal static string? Python => PythonCommand.Value;

    internal static ProcessStartInfo Info(
        string file,
        IEnumerable<string> arguments,
        bool redirect = false
    ) =>
        new(file, string.Join(" ", arguments.Select(Quote)))
        {
            UseShellExecute = false,
            RedirectStandardOutput = redirect,
            RedirectStandardError = redirect,
        };

    /// <summary>Quotes one argument for the command line of a child process, as the C runtime splits it.</summary>
    internal static string Quote(string argument)
    {
        if (argument.Length > 0 && argument.IndexOfAny([' ', '\t', '"']) < 0)
        {
            return argument;
        }

        var quoted = new StringBuilder("\"");
        var backslashes = 0;
        foreach (var character in argument)
        {
            if (character == '\\')
            {
                backslashes++;
                continue;
            }

            if (character == '"')
            {
                quoted.Append('\\', (backslashes * 2) + 1).Append('"');
            }
            else
            {
                quoted.Append('\\', backslashes).Append(character);
            }

            backslashes = 0;
        }

        return quoted.Append('\\', backslashes * 2).Append('"').ToString();
    }

    private static string? FindPython()
    {
        var names =
            Environment.OSVersion.Platform == PlatformID.Win32NT
                ? new[] { "python", "python3" }
                : ["python3", "python"];
        foreach (var name in names)
        {
            try
            {
                using var process = Process.Start(Info(name, ["--version"], redirect: true));
                process!.StandardOutput.ReadToEnd();
                process.StandardError.ReadToEnd();
                process.WaitForExit();
                if (process.ExitCode == 0)
                {
                    return name;
                }
            }
            catch (System.ComponentModel.Win32Exception)
            {
                // Not on the path under this name.
            }
        }

        return null;
    }
}
