namespace AlsoAsked;

/// <summary>The metadata of one API response.</summary>
public sealed class ResponseMeta
{
    internal ResponseMeta() { }

    /// <summary>Gets the response's <c>X-Request-Id</c>, for support, or <see langword="null"/> when it had none.</summary>
    public string? RequestId { get; internal init; }

    /// <summary>Gets the response's usable <c>CF-Ray</c> header, or an error response's Cloudflare JSON <c>ray_id</c> when it is a non-empty string without a comma and no usable header was sent, or <see langword="null"/> when it had neither.</summary>
    public string? RayId { get; internal init; }

    /// <summary>Gets the credits left after the call, from <c>X-AlsoAsked-Credits</c>, or <see langword="null"/> when absent.</summary>
    public long? Credits { get; internal init; }

    /// <summary>Gets the rate limit, or <see langword="null"/> when any of its headers is missing.</summary>
    public RateLimit? RateLimit { get; internal init; }

    /// <summary>Gets the idempotency key the search call sent; <see langword="null"/> on other calls.</summary>
    public string? IdempotencyKey { get; internal init; }

    /// <summary>Gets whether the server returned an existing search for the idempotency key instead of creating one.</summary>
    public bool Replayed { get; internal init; }

    /// <summary>Returns a copy with the given values replacing the matching ones; an argument left out keeps its value.</summary>
    /// <param name="rayId">The new <see cref="RayId"/>, or <see langword="null"/> to keep it.</param>
    /// <param name="idempotencyKey">The new <see cref="IdempotencyKey"/>, or <see langword="null"/> to keep it.</param>
    /// <param name="replayed">The new <see cref="Replayed"/>, or <see langword="null"/> to keep it.</param>
    /// <returns>The copy.</returns>
    internal ResponseMeta With(
        string? rayId = null,
        string? idempotencyKey = null,
        bool? replayed = null
    ) =>
        new()
        {
            RequestId = RequestId,
            RayId = rayId ?? RayId,
            Credits = Credits,
            RateLimit = RateLimit,
            IdempotencyKey = idempotencyKey ?? IdempotencyKey,
            Replayed = replayed ?? Replayed,
        };
}
