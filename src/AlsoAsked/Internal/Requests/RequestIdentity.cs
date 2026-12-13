using System;
using System.Collections.Generic;
using System.Linq;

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

    /// <summary>Returns the identity with its server-supplied IDs passed through <paramref name="scrub"/>.</summary>
    /// <param name="scrub">Removes the client's API key from text.</param>
    /// <returns>The scrubbed identity.</returns>
    internal RequestIdentity Scrubbed(Func<string, string> scrub) =>
        new()
        {
            RequestIds = [.. RequestIds.Select(scrub)],
            RayIds = [.. RayIds.Select(scrub)],
            Method = Method,
            Path = Path,
            LastResponseAt = LastResponseAt,
            LastAttemptAt = LastAttemptAt,
        };
}
