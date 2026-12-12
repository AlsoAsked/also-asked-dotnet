using System.Collections.Generic;

namespace AlsoAsked.Tests.Conformance;

/// <summary>A named case of a manifest entry, with the languages it is limited to and the runtime condition it needs.</summary>
internal sealed record ManifestCase(string Name, IReadOnlyList<string>? OnlyFor, string? Requires);
