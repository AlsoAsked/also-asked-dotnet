using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;

namespace AlsoAsked.Tests.Conformance;

/// <summary>The result entry of one scenario or case: its status, the passes it ran and why it failed.</summary>
internal sealed class RunResult
{
    internal RunResult(string status, IEnumerable<string> pass, string? reason = null)
    {
        Status = status;
        Pass = [.. pass];
        Reason = reason;
    }

    internal string Status { get; }

    internal List<string> Pass { get; }

    internal string? Reason { get; }

    /// <summary>Gets or sets the normalised trace of an in-process run that passed.</summary>
    internal JsonNode? Trace { get; set; }

    internal bool Failed => Status == "failed";

    internal static RunResult FromFailures(IReadOnlyCollection<string> failures, string pass) =>
        failures.Count > 0
            ? new RunResult("failed", [pass], string.Join("; ", failures.Take(8)))
            : new RunResult("passed", [pass]);

    /// <summary>Combines the results of a scenario's passes: failed if either failed, with both passes listed.</summary>
    internal static RunResult Merge(RunResult? earlier, RunResult outcome)
    {
        if (earlier is null || earlier.Status is "skipped" or "not-applicable")
        {
            return earlier ?? outcome;
        }

        var failed = earlier.Failed || outcome.Failed;
        var reason = earlier.Failed ? earlier.Reason : outcome.Reason;
        return new RunResult(
            failed ? "failed" : "passed",
            earlier.Pass.Concat(outcome.Pass).Distinct(StringComparer.Ordinal),
            reason
        )
        {
            Trace = earlier.Trace ?? outcome.Trace,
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
        if (Trace is not null && !Failed)
        {
            node["trace"] = Trace.DeepClone();
        }

        return node;
    }
}
