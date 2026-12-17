using System;
using System.Net.Http;
using Microsoft.Extensions.Logging;

namespace AlsoAsked;

/// <summary>Options for <see cref="AlsoAskedClient"/>. Every property is optional.</summary>
/// <remarks>
/// The properties have setters, not <c>init</c> accessors, so C# 7.3 projects (the .NET Framework default) can set
/// them in an object initialiser. The client copies the options when it is constructed, so changing this object
/// afterwards doesn't affect a client already built from it.
/// </remarks>
public sealed class AlsoAskedClientOptions
{
    /// <summary>
    /// Gets or sets the environment the key must belong to: <see cref="ApiEnvironment.Live"/> or
    /// <see cref="ApiEnvironment.Sandbox"/>. An assertion, not a switch: when it is set and differs from the key's
    /// prefix, construction throws <see cref="ConfigurationException"/>. When unset, the environment is inferred
    /// from the key. Tests should set <see cref="ApiEnvironment.Sandbox"/>, so a live key fails locally.
    /// </summary>
    public string? Environment { get; set; }

    /// <summary>
    /// Gets or sets the base URL: the origin plus the version path, for example
    /// <c>https://sandbox.alsoaskedapi.com/v1.1</c>. When unset, it is inferred from the key prefix. A custom base URL
    /// turns off inference and the prefix check. It must use <c>https</c>, except to a loopback host, and must
    /// include the version path.
    /// </summary>
    public Uri? BaseUrl { get; set; }

    /// <summary>
    /// Gets or sets the total limit per attempt, covering connecting, the response headers and reading the body, as a
    /// <see cref="TimeSpan"/>. When unset, 130 seconds for every operation; when set, it applies to every request.
    /// Each operation can override it for one call through <see cref="RequestOptions"/>.
    /// Each attempt's timeout is capped by the call's remaining wait timeout and cancellation token. After the response
    /// headers arrive, a body read also fails after 30 seconds without a byte.
    /// </summary>
    public TimeSpan? RequestTimeout { get; set; }

    /// <summary>
    /// Gets or sets the number of retries after no response, a 5xx or a 429. When unset, 2; 0 turns retries off.
    /// Retries of a 409 don't count. Each operation can override it for one call through
    /// <see cref="RequestOptions"/>.
    /// </summary>
    public int? MaxRetries { get; set; }

    /// <summary>
    /// Gets or sets the longest 429 <c>Retry-After</c> the client sleeps for before a retry, as a
    /// <see cref="TimeSpan"/>. When unset, 60 seconds; <see cref="TimeSpan.Zero"/> raises the 429 at once. Polls
    /// inside <see cref="AlsoAskedClient.PerformSearchAsync"/> and <see cref="AlsoAskedClient.WaitForSearchAsync"/>
    /// are bounded by their wait timeout instead. Each operation can override it for one call through
    /// <see cref="RequestOptions"/>.
    /// </summary>
    /// <remarks>
    /// <inheritdoc cref="AlsoAskedClient.GetAccountAsync" path="/remarks"/>
    /// <para>A <c>MaxRetryWait</c> of zero leaves that unchanged.</para>
    /// </remarks>
    public TimeSpan? MaxRetryWait { get; set; }

    /// <summary>
    /// Gets or sets the <see cref="System.Net.Http.HttpClient"/> to send requests through. It supplies only the
    /// transport: the client sets the URL and headers per request. An injected client keeps its own redirect
    /// setting, and its <see cref="System.Net.Http.HttpClient.Timeout"/> caps each attempt, so build its handler with
    /// <c>AllowAutoRedirect = false</c> and set <c>Timeout = Timeout.InfiniteTimeSpan</c>; its handler also decides
    /// response compression. When unset, the client uses one shared instance that never follows redirects and lets
    /// the HTTP stack negotiate and decode response compression.
    /// </summary>
    public HttpClient? HttpClient { get; set; }

    /// <summary>Gets or sets the text appended to the User-Agent header after a space.</summary>
    public string? UserAgentSuffix { get; set; }

    /// <summary>
    /// Gets or sets an optional <see cref="ILogger"/> that receives one debug-level diagnostic per request attempt,
    /// retry or response. Log lines never contain the API key, the webhook signing key, request or response bodies,
    /// or full header maps. When unset, nothing is logged. Exceptions thrown by the logger are caught and dropped, so
    /// a logger never changes a call's outcome.
    /// </summary>
    public ILogger? Logger { get; set; }
}
