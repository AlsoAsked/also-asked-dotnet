using System.Collections.Generic;
using System.Text.Json.Nodes;

namespace AlsoAsked.Tests.Conformance;

/// <summary>A scenario run's raw observation and the runner-only checks the central checker doesn't make.</summary>
internal sealed record ScenarioRun(JsonObject Observation, IReadOnlyList<string> Problems);
