namespace AlsoAsked.Tests.Conformance;

/// <summary>A request the transport saw: its text, the virtual time it arrived and its lane's start.</summary>
internal sealed record LoggedRequest(string Request, double Mono, double? Origin);
