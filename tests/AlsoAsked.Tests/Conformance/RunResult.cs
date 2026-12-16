using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;

namespace AlsoAsked.Tests.Conformance;

/// <summary>
/// The result entry of one scenario or case: its status, the passes it ran, the passes a runtime condition left out
/// and why it failed.
/// </summary>
internal sealed class RunResult
{
    internal RunResult(
        string status,
        IEnumerable<string> pass,
        string? reason = null,
        IReadOnlyDictionary<string, string>? notApplicable = null
    )
    {
        Status = status;
        Pass = [.. pass];
        Reason = reason;
        NotApplicable = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (name, why) in notApplicable ?? new Dictionary<string, string>())
        {
            NotApplicable[name] = why;
        }
    }

    internal string Status { get; }

    internal List<string> Pass { get; }

    internal string? Reason { get; }

    /// <summary>Gets the passes a <c>requires</c> condition left out on this runtime, each with its reason.</summary>
    internal Dictionary<string, string> NotApplicable { get; }

    /// <summary>Gets or sets the normalised trace of an in-process run that passed.</summary>
    internal JsonNode? Trace { get; set; }

    /// <summary>Gets or sets a note the central checker adds, such as whether the proxy saw a CONNECT.</summary>
    internal string? Note { get; set; }

    internal bool Failed => Status == "failed";

    internal static RunResult FromFailures(IReadOnlyCollection<string> failures, string pass) =>
        failures.Count > 0
            ? new RunResult("failed", [pass], string.Join("; ", failures.Take(8)))
            : new RunResult("passed", [pass]);

    /// <summary>The result of a pass a runtime condition leaves out: nothing ran, and the pass is not applicable.</summary>
    internal static RunResult LeftOut(string pass, string reason) =>
        new("not-applicable", [], reason, new Dictionary<string, string> { [pass] = reason });

    /// <summary>Reads a result entry the central checker wrote.</summary>
    internal static RunResult FromJson(JsonNode? entry)
    {
        var notApplicable = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (name, why) in entry.At("notApplicable").Entries())
        {
            if (why.Str() is { } text)
            {
                notApplicable[name] = text;
            }
        }

        return new RunResult(
            entry.At("status").Str() ?? "failed",
            entry.At("pass").Strings(),
            entry.At("reason").Str(),
            notApplicable
        )
        {
            Trace = entry.At("trace")?.DeepClone(),
            Note = entry.At("note").Str(),
        };
    }

    /// <summary>
    /// Combines the results of a scenario's passes: failed if either failed, with the passes that ran listed and the
    /// passes left out kept under <c>notApplicable</c>.
    /// </summary>
    internal static RunResult Merge(RunResult? earlier, RunResult outcome)
    {
        if (earlier is null || earlier.Status == "skipped")
        {
            return earlier ?? outcome;
        }

        var notApplicable = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (name, why) in earlier.NotApplicable.Concat(outcome.NotApplicable))
        {
            notApplicable[name] = why;
        }

        var passes = earlier.Pass.Concat(outcome.Pass).Distinct(StringComparer.Ordinal).ToList();
        if (passes.Count == 0)
        {
            return new RunResult(
                "not-applicable",
                [],
                earlier.Reason ?? outcome.Reason,
                notApplicable
            );
        }

        var ran = new[] { earlier, outcome }.Where(result => result.Pass.Count > 0).ToList();
        return new RunResult(
            ran.Any(result => result.Failed) ? "failed" : "passed",
            passes,
            ran.FirstOrDefault(result => result.Failed)?.Reason,
            notApplicable
        )
        {
            Trace = earlier.Trace ?? outcome.Trace,
            Note = earlier.Note ?? outcome.Note,
        };
    }

    internal JsonObject ToJson()
    {
        var node = new JsonObject { ["status"] = Status };
        if (Reason is not null)
        {
            node["reason"] = Reason;
        }

        var passes = new JsonArray();
        foreach (var pass in Pass)
        {
            passes.Add(pass);
        }

        node["pass"] = passes;
        if (Status != "not-applicable" && NotApplicable.Count > 0)
        {
            var leftOut = new JsonObject();
            foreach (
                var (pass, reason) in NotApplicable.OrderBy(
                    pair => pair.Key,
                    StringComparer.Ordinal
                )
            )
            {
                leftOut[pass] = reason;
            }

            node["notApplicable"] = leftOut;
        }

        if (Note is not null)
        {
            node["note"] = Note;
        }

        if (Trace is not null && !Failed)
        {
            node["trace"] = Trace.DeepClone();
        }

        return node;
    }
}
