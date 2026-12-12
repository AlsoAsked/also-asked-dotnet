using System.Collections.Generic;

namespace AlsoAsked.Tests.Conformance;

/// <summary>One scenario of the manifest: its file, tags, the languages it is limited to and its cases.</summary>
internal sealed record ManifestEntry(
    string Id,
    string File,
    IReadOnlyList<string> Tags,
    IReadOnlyList<string>? OnlyFor,
    string? Requires,
    IReadOnlyList<ManifestCase> Cases
);
