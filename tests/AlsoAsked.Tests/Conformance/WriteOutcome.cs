namespace AlsoAsked.Tests.Conformance;

/// <summary>Where the run wrote its raw observations, or its merged results once the central checker checked them.</summary>
internal sealed record WriteOutcome(string? ResultsPath, bool PythonMissing, string Observations);
