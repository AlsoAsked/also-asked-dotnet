namespace AlsoAsked;

/// <summary>
/// The optional inputs of <see cref="AlsoAskedClient.PerformSearchAsync"/> and
/// <see cref="AlsoAskedClient.StartSearchAsync"/>. An unset property is left out of the request, so the server's
/// default applies.
/// </summary>
/// <remarks>
/// The properties have setters, not <c>init</c> accessors, so C# 7.3 projects (the .NET Framework default) can set
/// them in an object initialiser. The client copies the options when the call starts, so changing this object
/// during the call, or reusing it for the next one, doesn't affect a call already made.
/// </remarks>
public sealed class SearchOptions
{
    /// <summary>
    /// Gets or sets the language code, a <see cref="AlsoAsked.Language"/> constant or a raw code. Codes are
    /// case-sensitive: <c>zh-CN</c> works and <c>zh-cn</c> gets a 422; Hebrew is <c>iw</c>. When unset, the server
    /// uses <c>en</c>.
    /// </summary>
    public string? Language { get; set; }

    /// <summary>
    /// Gets or sets the region code, a <see cref="AlsoAsked.Region"/> constant or a raw code. Codes are
    /// case-sensitive: <c>gb</c> works and <c>GB</c> gets a 422. When unset, the server uses <c>us</c>.
    /// </summary>
    public string? Region { get; set; }

    /// <summary>
    /// Gets or sets how many levels of questions to fetch, 1 to 3. Depth 1 or 2 costs one credit per unique term
    /// without stored results, depth 3 costs four. When unset, the server uses 2.
    /// </summary>
    public int? Depth { get; set; }

    /// <summary>
    /// Gets or sets whether to fetch new results instead of using stored ones. <see langword="true"/> charges every
    /// term. When unset, the server uses <see langword="false"/>.
    /// </summary>
    public bool? Fresh { get; set; }

    /// <summary>
    /// Gets or sets whether the search sends webhook events. When unset, the server uses <see langword="true"/>.
    /// Set <see langword="false"/> for searches too large to receive within the 30-second delivery limit.
    /// </summary>
    public bool? NotifyWebhooks { get; set; }

    /// <summary>Gets or sets the location to search from. When unset, the server picks one for the region.</summary>
    public Coordinates? Coordinates { get; set; }

    /// <summary>
    /// Gets or sets the idempotency key, 1 to 255 visible ASCII characters with no space, <c>"</c>, <c>,</c> or
    /// <c>\</c>. When unset, the client generates one per call. Pass a stored key for your own retries, a queue
    /// redelivery or a cron re-run: a resend must keep the same terms in the same order, because the server compares
    /// them in order, and a key reused for a different search gets <see cref="IdempotencyKeyMismatchException"/>.
    /// </summary>
    public string? IdempotencyKey { get; set; }

    /// <summary>Returns a copy of every option except the idempotency key.</summary>
    /// <returns>The copy.</returns>
    internal SearchOptions CopyWithoutKey() =>
        new()
        {
            Language = Language,
            Region = Region,
            Depth = Depth,
            Fresh = Fresh,
            NotifyWebhooks = NotifyWebhooks,
            Coordinates = Coordinates,
        };
}
