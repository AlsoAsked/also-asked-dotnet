using System.Collections.Generic;

namespace AlsoAsked.Tests.Conformance;

/// <summary>A <c>requires</c> condition of the manifest: the passes it may leave out and who may claim it.</summary>
internal sealed record Condition(IReadOnlyList<string> Passes, IReadOnlyList<string>? Languages);
