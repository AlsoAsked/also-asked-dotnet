using System;

namespace AlsoAsked;

/// <summary>
/// The optional per-call overrides of the client's timeout and retry options, passed to every
/// <see cref="AlsoAskedClient"/> operation. An unset property uses the client's option or its default.
/// </summary>
/// <remarks>
/// The properties have setters, not <c>init</c> accessors, so C# 7.3 projects (the .NET Framework default) can set
/// them in an object initialiser. The client copies the options when the call starts, so changing this object during
/// the call, or reusing it for the next one, doesn't affect a call already made.
/// </remarks>
public sealed class RequestOptions
{
    /// <summary>
    /// Gets or sets the overall limit of <see cref="AlsoAskedClient.PerformSearchAsync"/> and
    /// <see cref="AlsoAskedClient.WaitForSearchAsync"/>, including reading the final body, as a
    /// <see cref="TimeSpan"/>. When unset, 20 minutes. Setting it on any other operation throws
    /// <see cref="InvalidArgumentException"/>, because those operations have no waiting bound.
    /// </summary>
    public TimeSpan? WaitTimeout { get; set; }

    /// <summary>
    /// Gets or sets the per-call limit for each attempt, covering connecting, the response headers and reading the
    /// body, as a <see cref="TimeSpan"/>. It must be above zero. When unset, the client's
    /// <see cref="AlsoAskedClientOptions.RequestTimeout"/> or its default of 130 seconds applies. The limit applies
    /// to this call only, including its retries and polls.
    /// </summary>
    public TimeSpan? RequestTimeout { get; set; }

    /// <summary>
    /// Gets or sets the per-call number of retries after no response, a 5xx or a 429; when
    /// <see langword="null"/>, the client's <see cref="AlsoAskedClientOptions.MaxRetries"/>. Zero turns retries off.
    /// </summary>
    public int? MaxRetries { get; set; }

    /// <summary>
    /// Gets or sets the per-call longest 429 <c>Retry-After</c> wait, as a <see cref="TimeSpan"/>; when
    /// <see langword="null"/>, the client's <see cref="AlsoAskedClientOptions.MaxRetryWait"/>.
    /// </summary>
    public TimeSpan? MaxRetryWait { get; set; }
}
