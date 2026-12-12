namespace AlsoAsked.Tests.Conformance;

/// <summary>What one run of a webhook vector produced: the event or the exception, and how the body was read.</summary>
internal sealed record VectorOutcome(object? Value, int ChunksRead, bool SynchronousRead);
