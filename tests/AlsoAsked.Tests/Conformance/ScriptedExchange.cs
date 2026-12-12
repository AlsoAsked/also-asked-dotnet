using System.Collections.Generic;
using System.Text.Json.Nodes;

namespace AlsoAsked.Tests.Conformance;

/// <summary>One scripted exchange of a scenario, with what the transport saw of it.</summary>
internal sealed class ScriptedExchange
{
    internal ScriptedExchange(JsonNode spec, double dateOffsetSeconds)
    {
        Spec = spec;
        Id = spec.At("id").Str() ?? string.Empty;
        Request = spec.At("request")!;
        Reply = spec.At("reply")!;
        Lane = spec.Has("lane") ? (int?)spec.At("lane").Num() : null;
        DateOffsetSeconds = dateOffsetSeconds;
    }

    internal JsonNode Spec { get; }

    internal string Id { get; }

    internal JsonNode Request { get; }

    internal JsonNode Reply { get; }

    internal int? Lane { get; }

    /// <summary>Gets the window start the reply's <c>Date</c> reports, in seconds since the scenario started.</summary>
    internal double DateOffsetSeconds { get; }

    internal List<string> Failures { get; } = [];

    internal string? Key { get; set; }
}
