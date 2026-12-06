namespace AlsoAsked;

/// <summary>The metadata of one API response.</summary>
public sealed class ResponseMeta
{
    internal ResponseMeta() { }

    /// <summary>Gets the response's <c>X-Request-Id</c>, for support, or <see langword="null"/> when it had none.</summary>
    public string? RequestId { get; internal init; }

    /// <summary>Gets the response's <c>CF-Ray</c>, or <see langword="null"/> when it had none.</summary>
    public string? RayId { get; internal init; }

    /// <summary>Gets the credits left after the call, from <c>X-AlsoAsked-Credits</c>, or <see langword="null"/> when absent.</summary>
    public long? Credits { get; internal init; }

    /// <summary>Gets the rate limit, or <see langword="null"/> when any of its headers is missing.</summary>
    public RateLimit? RateLimit { get; internal init; }

    /// <summary>Gets the idempotency key the search call sent; <see langword="null"/> on other calls.</summary>
    public string? IdempotencyKey { get; internal init; }

    /// <summary>Gets whether the server returned an existing search for the idempotency key instead of creating one.</summary>
    public bool Replayed { get; internal init; }
}
