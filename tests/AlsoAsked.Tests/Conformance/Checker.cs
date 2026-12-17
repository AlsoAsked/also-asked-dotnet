using System;
using System.Diagnostics;
using System.IO;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using AlsoAsked.Tests.Support;

namespace AlsoAsked.Tests.Conformance;

/// <summary>Talks to the central observation checker's <c>--serve</c> JSON-lines mode.</summary>
internal sealed class Checker : IDisposable
{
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
}
