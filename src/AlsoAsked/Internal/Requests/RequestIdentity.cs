using System;
using System.Collections.Generic;

namespace AlsoAsked.Internal.Requests;

/// <summary>The facts that identify a request in an error message.</summary>
internal sealed class RequestIdentity
{
    internal IReadOnlyList<string> RequestIds { get; init; } = [];

    internal IReadOnlyList<string> RayIds { get; init; } = [];

    /// <summary>Gets the last request ID the request saw, or null when no response had one.</summary>
    internal string? LastRequestId =>
        RequestIds.Count == 0 ? null : RequestIds[RequestIds.Count - 1];

    internal string Method { get; init; } = string.Empty;

    internal string Path { get; init; } = string.Empty;

    internal DateTimeOffset? LastResponseAt { get; init; }

    internal DateTimeOffset? LastAttemptAt { get; init; }
}
