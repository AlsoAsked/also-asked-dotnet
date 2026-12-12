using System.Collections.Generic;

namespace AlsoAsked.Internal.Errors;

/// <summary>The requests a call sent: every request and Ray ID seen, the attempts and the idempotency key.</summary>
/// <param name="RequestIds">Every request ID seen, in order.</param>
/// <param name="RayIds">Every Ray ID seen, in order.</param>
/// <param name="Attempts">The number of attempts sent.</param>
/// <param name="IdempotencyKey">The key the call sent, or null.</param>
internal sealed record RequestHistory(
    IReadOnlyList<string> RequestIds,
    IReadOnlyList<string> RayIds,
    int Attempts,
    string? IdempotencyKey
);
