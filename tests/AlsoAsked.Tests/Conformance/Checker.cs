using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using AlsoAsked.Tests.Support;

namespace AlsoAsked.Tests.Conformance;

/// <summary>Talks to the central observation checker's <c>--serve</c> JSON-lines mode.</summary>
internal sealed class Checker : IDisposable
{
#if NETFRAMEWORK
    private Checker()
    {
    }

    internal static Checker Start() => new();

#pragma warning disable CA1822 // The checker is used through an instance on both runtimes.
    internal Task<JsonObject> CheckDocumentAsync(JsonObject document)
    {
        var python =
            ProcessLaunch.Python
            ?? throw new InvalidOperationException("Python 3 isn't on the path.");
        var path = Path.Combine(
            Path.GetTempPath(),
            $"alsoasked-observations-{Guid.NewGuid():N}.json"
        );
        try
        {
            File.WriteAllText(path, document.ToJsonString());
            var info = ProcessLaunch.Info(
                python,
                [
                    Path.Combine(Corpus.ConformanceDir, "tools", "check_observations.py"),
                    path,
                    "--language",
                    Corpus.Language,
                ],
                redirect: true
            );
            info.StandardOutputEncoding = new UTF8Encoding(false);
            info.StandardErrorEncoding = new UTF8Encoding(false);
            info.EnvironmentVariables["PYTHONIOENCODING"] = "utf-8";
            info.EnvironmentVariables["PYTHONUTF8"] = "1";
            using var process =
                Process.Start(info)
                ?? throw new InvalidOperationException("The observation checker didn't start.");
            var output = process.StandardOutput.ReadToEnd();
            var error = process.StandardError.ReadToEnd();
            process.WaitForExit();
            if (string.IsNullOrWhiteSpace(output))
            {
                throw new InvalidOperationException(
                    $"The observation checker failed with exit code {process.ExitCode}: {error}"
                );
            }

            return Task.FromResult(
                JsonNode.Parse(output) as JsonObject
                    ?? throw new InvalidOperationException(
                        $"The observation checker answered a non-object: {output}"
                    )
            );
        }
        finally
        {
            File.Delete(path);
        }
    }
#pragma warning restore CA1822

    public void Dispose()
    {
    }
#else
    private readonly Process process;
    private readonly StreamWriter input;
    private readonly StreamReader output;
    private readonly Task<string> error;

    private Checker(Process process)
    {
        this.process = process;
        input = process.StandardInput;
        output = process.StandardOutput;
        error = process.StandardError.ReadToEndAsync();
    }

    internal static Checker Start()
    {
        var python = ProcessLaunch.Python
            ?? throw new InvalidOperationException("Python 3 isn't on the path.");
        var info = ProcessLaunch.Info(
            python,
            [
                Path.Combine(Corpus.ConformanceDir, "tools", "check_observations.py"),
                "--serve",
                "--language",
                Corpus.Language,
            ],
            redirect: true
        );
        info.RedirectStandardInput = true;
        var started = Process.Start(info)
            ?? throw new InvalidOperationException("The observation checker didn't start.");
        return new Checker(started);
    }

    internal async Task<JsonObject> CheckDocumentAsync(JsonObject document)
    {
        var request = new JsonObject { ["op"] = "document", ["document"] = document.DeepClone() };
        await input.WriteLineAsync(request.ToJsonString()).ConfigureAwait(false);
        await input.FlushAsync().ConfigureAwait(false);
        var line = await output.ReadLineAsync().ConfigureAwait(false);
        if (line is null)
        {
            throw new InvalidOperationException(
                $"The observation checker exited before answering: {await error.ConfigureAwait(false)}"
            );
        }

        var answer =
            JsonNode.Parse(line) as JsonObject
            ?? throw new InvalidOperationException(
                $"The observation checker answered a non-object: {line}"
            );
        if (answer["error"] is { } problem)
        {
            throw new InvalidOperationException($"The observation checker failed: {problem}");
        }

        return answer;
    }

    public void Dispose()
    {
        try
        {
            input.WriteLine("""{"op":"quit"}""");
            input.Flush();
        }
        catch (IOException)
        {
            // The checker is already gone.
        }

        if (!process.WaitForExit(5000))
        {
            try
            {
                process.Kill();
                process.WaitForExit();
            }
            catch (InvalidOperationException)
            {
                // It exited between the checks.
            }
        }

        input.Dispose();
        output.Dispose();
        process.Dispose();
    }
#endif
}
