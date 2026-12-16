using System.Collections.Generic;
using System.Text.Json.Nodes;

namespace AlsoAsked.Tests.Conformance;

/// <summary>One raw request the in-process transport saw, with the exchange it consumed and the virtual time it arrived.</summary>
internal sealed record LoggedRequest(
    string? Exchange,
    string Method,
    string Path,
    string UrlPath,
    IReadOnlyList<KeyValuePair<string, string>> Query,
    IReadOnlyList<KeyValuePair<string, string>> Headers,
    JsonNode? Body,
    bool BodyPresent,
    double? TimeToHeaders,
    double At,
    double? LaneStartedAt
);
