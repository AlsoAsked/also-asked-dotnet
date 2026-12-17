using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using AlsoAsked.Internal.Configuration;
using AlsoAsked.Internal.Errors;
using AlsoAsked.Internal.Http;
using AlsoAsked.Internal.Requests;
using AlsoAsked.Internal.Validation;

namespace AlsoAsked;

/// <summary>
/// The client for the AlsoAsked API. Create one and share it: it is immutable after construction and safe to use from
/// many threads and tasks at once.
/// </summary>
/// <remarks>
/// Every method accepts a <see cref="CancellationToken"/>. Cancelling neither stops nor refunds a search, and an
/// idempotency key the client generated is lost on cancellation unless you read or supplied it.
/// </remarks>
public sealed class AlsoAskedClient
{
    private static readonly Lazy<HttpClient> SharedClient = new(CreateSharedClient);

    private readonly ClientConfig config;
    private readonly Seams seams;
    private readonly RequestErrors errors;
    private readonly RetryLoop loop;

    /// <summary>Creates a client for an API key.</summary>
    /// <param name="apiKey">
    /// The API key. <c>aa-live-</c> keys use the live API and <c>aa-sandbox-</c> keys the sandbox. It never appears in
    /// any string form, message or log line.
    /// </param>
    /// <param name="options">
    /// The client options, or <see langword="null"/> for the defaults. They are copied here, so later changes to the
    /// object don't affect the client.
    /// </param>
    /// <exception cref="ConfigurationException">
    /// The key is empty, holds whitespace or control characters, or has an unknown prefix without
    /// <see cref="AlsoAskedClientOptions.BaseUrl"/>; or <see cref="AlsoAskedClientOptions.Environment"/> doesn't match
    /// the key; or the base URL isn't usable.
    /// </exception>
    public AlsoAskedClient(string apiKey, AlsoAskedClientOptions? options = null)
        : this(apiKey, options, new Seams()) { }

    internal AlsoAskedClient(string apiKey, AlsoAskedClientOptions? options, Seams seams)
    {
        this.seams = seams;
        config = ClientConfig.Create(apiKey, options ?? new AlsoAskedClientOptions());
        seams.Probe?.ConfigResolved(config);
        errors = new RequestErrors(seams.Time, apiKey);
        var transport = seams.Transport
            ?? new HttpClientTransport(
                config.HttpClient ?? SharedClient.Value,
                config.HttpClient is null
            );
        loop = new RetryLoop(new Attempts(config, seams, transport), errors, seams, config.Logger);
    }

    /// <summary>
    /// Gets the environment the client talks to, <see cref="ApiEnvironment.Live"/> or
    /// <see cref="ApiEnvironment.Sandbox"/>: the <see cref="AlsoAskedClientOptions.Environment"/> option when
    /// given, otherwise the API key's prefix, even with a custom <see cref="AlsoAskedClientOptions.BaseUrl"/>.
    /// It is <see langword="null"/> when neither gives it: a custom base URL and a key without a known prefix.
    /// </summary>
    public string? Environment => config.Environment;

    /// <summary>
    /// Creates a client from the <c>ALSOASKED_API_KEY</c> environment variable and, if it is set and not empty,
    /// <c>ALSOASKED_BASE_URL</c>, which is treated exactly as <see cref="AlsoAskedClientOptions.BaseUrl"/>.
    /// </summary>
    /// <param name="options">
    /// The client options, or <see langword="null"/> for the defaults. A <see cref="AlsoAskedClientOptions.BaseUrl"/>
    /// set here wins over <c>ALSOASKED_BASE_URL</c>. They are copied here, so later changes to the object don't affect
    /// the client.
    /// </param>
    /// <returns>The client.</returns>
    /// <exception cref="ConfigurationException"><c>ALSOASKED_API_KEY</c> is unset or the key isn't usable.</exception>
    public static AlsoAskedClient FromEnvironmentVariables(
        AlsoAskedClientOptions? options = null
    ) => FromEnvironmentVariables(options, new Seams());

    internal static AlsoAskedClient FromEnvironmentVariables(
        AlsoAskedClientOptions? options,
        Seams seams,
        Func<string, string?>? read = null
    )
    {
        read ??= System.Environment.GetEnvironmentVariable;
        var key = read("ALSOASKED_API_KEY");
        if (string.IsNullOrEmpty(key))
        {
            throw new ConfigurationException(
                "The environment variable ALSOASKED_API_KEY is not set. Create a key at https://alsoasked.com/developer/keys."
            );
        }

        var given = options ?? new AlsoAskedClientOptions();
        var baseUrl = given.BaseUrl is null ? read("ALSOASKED_BASE_URL") : null;
        var resolved = given;
        if (!string.IsNullOrEmpty(baseUrl))
        {
            if (!Uri.TryCreate(baseUrl, UriKind.Absolute, out var parsed))
            {
                throw new ConfigurationException("ALSOASKED_BASE_URL isn't a valid URL.");
            }

            resolved = Copy(given);
            resolved.BaseUrl = parsed;
        }

        return new AlsoAskedClient(key!, resolved, seams);
    }

    /// <summary>Gets the account the API key belongs to.</summary>
    /// <remarks>
    /// Under the defaults, a call can block for up to 152 seconds (about 2.5 minutes) before the last response
    /// headers arrive, over every retry. Reading a large body adds time beyond the response headers: each 30-second gap without bytes fails,
    /// and each attempt's timeout and the cancellation token bound the whole exchange.
    /// </remarks>
    /// <example>
    /// <code language="csharp">
    /// using AlsoAsked;
    ///
    /// var client = AlsoAskedClient.FromEnvironmentVariables();
    /// var account = await client.GetAccountAsync();
    ///
    /// Console.WriteLine($"Plan: {account.PlanType}");
    /// Console.WriteLine(
    ///     $"Credits: {account.Credits} (plan {account.PlanCredits}, pay as you go {account.PayAsYouGoCredits})"
    /// );
    /// if (account.Meta.RateLimit is { } rateLimit)
    /// {
    ///     Console.WriteLine($"Rate limit: {rateLimit.Remaining} of {rateLimit.Limit} left");
    /// }
    /// </code>
    /// </example>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <param name="requestTimeout">
    /// The per-call limit per attempt, covering connecting, response headers and reading the body, as a
    /// <see cref="TimeSpan"/>; when <see langword="null"/>, the client's <see cref="AlsoAskedClientOptions.RequestTimeout"/> or its default.
    /// </param>
    /// <param name="maxRetries">
    /// The per-call number of retries after no response, a 5xx or a 429; when <see langword="null"/>, the client's
    /// <see cref="AlsoAskedClientOptions.MaxRetries"/>. Zero turns retries off.
    /// </param>
    /// <param name="maxRetryWait">
    /// The per-call longest 429 <c>Retry-After</c> wait, as a <see cref="TimeSpan"/>; when <see langword="null"/>, the
    /// client's <see cref="AlsoAskedClientOptions.MaxRetryWait"/>.
    /// </param>
    /// <returns>The account, with the response's <see cref="Account.Meta"/>.</returns>
    [SuppressMessage(
        "Design",
        "CA1068:CancellationToken parameters must come last",
        Justification = "The contract places the per-call overrides after the cancellation token."
    )]
    public async Task<Account> GetAccountAsync(
        CancellationToken cancellationToken = default,
        TimeSpan? requestTimeout = null,
        int? maxRetries = null,
        TimeSpan? maxRetryWait = null
    )
    {
        var overrides = CallOverrides.Create(requestTimeout, maxRetries, maxRetryWait);
        var outcome = await SendAsync(
                "GET",
                "/account",
                cancellationToken: cancellationToken,
                overrides: overrides
            )
            .ConfigureAwait(false);
        return SearchFlow.ReadAccount(errors, outcome);
    }

    /// <summary>Gets one page of the search history, newest first.</summary>
    /// <remarks>
    /// <inheritdoc cref="GetAccountAsync" path="/remarks"/>
    /// </remarks>
    /// <example>
    /// <code language="csharp">
    /// using AlsoAsked;
    ///
    /// var client = AlsoAskedClient.FromEnvironmentVariables();
    /// var page = await client.ListSearchesAsync(page: 1, count: 4);
    ///
    /// foreach (var summary in page.Results)
    /// {
    ///     if (summary.Deleted)
    ///     {
    ///         Console.WriteLine($"{summary.Id}: deleted");
    ///     }
    ///     else
    ///     {
    ///         Console.WriteLine($"{summary.Id}: {summary.Status} {string.Join(", ", summary.Terms)}");
    ///     }
    /// }
    /// Console.WriteLine($"Page {page.Page} of {page.Total} searches");
    /// if (page.Meta.RateLimit is { } rateLimit)
    /// {
    ///     Console.WriteLine($"Rate limit remaining: {rateLimit.Remaining}");
    /// }
    /// </code>
    /// </example>
    /// <param name="page">The page, from 1. When <see langword="null"/>, the server uses 1.</param>
    /// <param name="count">
    /// The searches per page, 1 to 100. When <see langword="null"/>, the server uses 10.
    /// </param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <param name="requestTimeout">
    /// The per-call limit per attempt, covering connecting, response headers and reading the body, as a
    /// <see cref="TimeSpan"/>; when <see langword="null"/>, the client's <see cref="AlsoAskedClientOptions.RequestTimeout"/> or its default.
    /// </param>
    /// <param name="maxRetries">
    /// The per-call number of retries after no response, a 5xx or a 429; when <see langword="null"/>, the client's
    /// <see cref="AlsoAskedClientOptions.MaxRetries"/>. Zero turns retries off.
    /// </param>
    /// <param name="maxRetryWait">
    /// The per-call longest 429 <c>Retry-After</c> wait, as a <see cref="TimeSpan"/>; when <see langword="null"/>, the
    /// client's <see cref="AlsoAskedClientOptions.MaxRetryWait"/>.
    /// </param>
    /// <returns>
    /// The page. Its <see cref="SearchPage.Meta"/> carries the rate limit, for pacing a long walk.
    /// </returns>
    [SuppressMessage(
        "Design",
        "CA1068:CancellationToken parameters must come last",
        Justification = "The contract places the per-call overrides after the cancellation token."
    )]
    public async Task<SearchPage> ListSearchesAsync(
        int? page = null,
        int? count = null,
        CancellationToken cancellationToken = default,
        TimeSpan? requestTimeout = null,
        int? maxRetries = null,
        TimeSpan? maxRetryWait = null
    )
    {
        var overrides = CallOverrides.Create(requestTimeout, maxRetries, maxRetryWait);
        return await ListPageAsync(page, count, false, overrides, cancellationToken)
            .ConfigureAwait(false);
    }

    private async Task<SearchPage> ListPageAsync(
        int? page,
        int? count,
        bool iterating,
        CallOverrides overrides,
        CancellationToken cancellationToken
    )
    {
        var query = new List<string>();
        if (page is { } pageValue)
        {
            query.Add("page=" + pageValue.ToString(CultureInfo.InvariantCulture));
        }

        if (count is { } countValue)
        {
            query.Add("count=" + countValue.ToString(CultureInfo.InvariantCulture));
        }

        var outcome = await SendAsync(
                "GET",
                "/search",
                query: query.Count > 0 ? "?" + string.Join("&", query) : string.Empty,
                iteratorPage: iterating ? page : null,
                cancellationToken: cancellationToken,
                overrides: overrides
            )
            .ConfigureAwait(false);
        return SearchFlow.ReadPage(errors, outcome);
    }

    /// <summary>Gets a search by its ID, with its results.</summary>
    /// <remarks>
    /// <inheritdoc cref="GetAccountAsync" path="/remarks"/>
    /// </remarks>
    /// <example>
    /// <code language="csharp">
    /// using AlsoAsked;
    ///
    /// var client = AlsoAskedClient.FromEnvironmentVariables();
    /// var search = await client.GetSearchAsync("9J1VrsN0ku2E6xW8M5Xh3zylpfZgIcba");
    ///
    /// if (search.Deleted)
    /// {
    ///     Console.WriteLine("The search was deleted");
    /// }
    /// if (!search.IsComplete)
    /// {
    ///     Console.WriteLine($"Still {search.Status}; wait for it with WaitForSearchAsync");
    /// }
    /// foreach (var result in search.ResultsDepthFirst())
    /// {
    ///     // result.ResultsDepthFirst() yields only that question's descendants.
    ///     Console.WriteLine(result.Question);
    /// }
    /// </code>
    /// </example>
    /// <param name="searchId">The search ID: ASCII letters and digits.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <param name="requestTimeout">
    /// The per-call limit per attempt, covering connecting, response headers and reading the body, as a
    /// <see cref="TimeSpan"/>; when <see langword="null"/>, the client's <see cref="AlsoAskedClientOptions.RequestTimeout"/> or its default.
    /// </param>
    /// <param name="maxRetries">
    /// The per-call number of retries after no response, a 5xx or a 429; when <see langword="null"/>, the client's
    /// <see cref="AlsoAskedClientOptions.MaxRetries"/>. Zero turns retries off.
    /// </param>
    /// <param name="maxRetryWait">
    /// The per-call longest 429 <c>Retry-After</c> wait, as a <see cref="TimeSpan"/>; when <see langword="null"/>, the
    /// client's <see cref="AlsoAskedClientOptions.MaxRetryWait"/>.
    /// </param>
    /// <returns>The search. A deleted search has <see cref="Search.Deleted"/> true and no queries.</returns>
    /// <exception cref="NotFoundException">The search isn't in the search history.</exception>
    [SuppressMessage(
        "Design",
        "CA1068:CancellationToken parameters must come last",
        Justification = "The contract places the per-call overrides after the cancellation token."
    )]
    public async Task<Search> GetSearchAsync(
        string searchId,
        CancellationToken cancellationToken = default,
        TimeSpan? requestTimeout = null,
        int? maxRetries = null,
        TimeSpan? maxRetryWait = null
    )
    {
        var valid = Arguments.SearchId(searchId);
        var overrides = CallOverrides.Create(requestTimeout, maxRetries, maxRetryWait);
        var outcome = await SendAsync(
                "GET",
                Paths.Search(valid),
                cancellationToken: cancellationToken,
                overrides: overrides
            )
            .ConfigureAwait(false);
        return SearchFlow.ReadSearch(errors, outcome);
    }

    /// <summary>Deletes a search from the search history.</summary>
    /// <remarks>
    /// <inheritdoc cref="GetAccountAsync" path="/remarks"/>
    /// </remarks>
    /// <example>
    /// <code language="csharp">
    /// using AlsoAsked;
    ///
    /// var client = AlsoAskedClient.FromEnvironmentVariables();
    /// var meta = await client.DeleteSearchAsync("9J1VrsN0ku2E6xW8M5Xh3zylpfZgIcba");
    /// Console.WriteLine($"Deleted; request ID {meta.RequestId ?? "none"}");
    /// </code>
    /// </example>
    /// <param name="searchId">The search ID: ASCII letters and digits.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <param name="requestTimeout">
    /// The per-call limit per attempt, covering connecting, response headers and reading the body, as a
    /// <see cref="TimeSpan"/>; when <see langword="null"/>, the client's <see cref="AlsoAskedClientOptions.RequestTimeout"/> or its default.
    /// </param>
    /// <param name="maxRetries">
    /// The per-call number of retries after no response, a 5xx or a 429; when <see langword="null"/>, the client's
    /// <see cref="AlsoAskedClientOptions.MaxRetries"/>. Zero turns retries off.
    /// </param>
    /// <param name="maxRetryWait">
    /// The per-call longest 429 <c>Retry-After</c> wait, as a <see cref="TimeSpan"/>; when <see langword="null"/>, the
    /// client's <see cref="AlsoAskedClientOptions.MaxRetryWait"/>.
    /// </param>
    /// <returns>The response metadata of the DELETE; you may ignore it.</returns>
    /// <exception cref="NotFoundException">The search isn't in the search history.</exception>
    [SuppressMessage(
        "Design",
        "CA1068:CancellationToken parameters must come last",
        Justification = "The contract places the per-call overrides after the cancellation token."
    )]
    public async Task<ResponseMeta> DeleteSearchAsync(
        string searchId,
        CancellationToken cancellationToken = default,
        TimeSpan? requestTimeout = null,
        int? maxRetries = null,
        TimeSpan? maxRetryWait = null
    )
    {
        var valid = Arguments.SearchId(searchId);
        var overrides = CallOverrides.Create(requestTimeout, maxRetries, maxRetryWait);
        var outcome = await SendAsync(
                "DELETE",
                Paths.Search(valid),
                cancellationToken: cancellationToken,
                overrides: overrides
            )
            .ConfigureAwait(false);
        return outcome.Meta;
    }

    /// <summary>
    /// Performs a search and waits until it is complete. Costs one credit per unique term without stored results at
    /// depth 1 or 2 and four at depth 3, and <see cref="SearchOptions.Fresh"/> charges every term; on the sandbox
    /// every term costs sandbox credits, and terms that become equal after the server's trimming count once;
    /// identical terms are refused with <see cref="ValidationException"/>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The one break from the API's operation names: it sends the search and then waits. It typically takes 15 to 30
    /// seconds and can block for up to 20 minutes; in a web request, use <see cref="StartSearchAsync"/> and a
    /// webhook. A <see cref="CancellationToken"/> deadline can't be read, so to bound a search below about 100
    /// seconds set <paramref name="waitTimeout"/> or <see cref="AlsoAskedClientOptions.RequestTimeout"/>, or use
    /// <see cref="StartSearchAsync"/> and <see cref="WaitForSearchAsync"/>, and pass your own
    /// <see cref="SearchOptions.IdempotencyKey"/>.
    /// </para>
    /// <para>
    /// Under the defaults, the POST can block for up to 252 seconds (about 4.2 minutes) before its last response
    /// headers arrive, over every retry, and the whole call is bounded by <paramref name="waitTimeout"/> at 1200
    /// seconds (about 20.0 minutes). Reading a large body adds time beyond the response headers: each 30-second gap without bytes fails,
    /// and each attempt's timeout, <paramref name="waitTimeout"/> and the cancellation token bound the whole exchange.
    /// </para>
    /// <para>
    /// When no usable response arrives, the search may have been created and charged; the call throws
    /// <see cref="SearchOutcomeUnknownException"/>. To get it without paying twice, call
    /// <c>PerformSearchAsync(terms, new SearchOptions { IdempotencyKey = "..." })</c> again with the same terms in
    /// the same order and the same options, setting <see cref="SearchOptions.IdempotencyKey"/> to the exception's
    /// key, before its <see cref="SearchOutcomeUnknownException.RetryBefore"/>.
    /// </para>
    /// <para>
    /// When a poll fails after the search was created, the call throws the poll's exception with
    /// <see cref="AlsoAskedException.SearchId"/> set, <see cref="AlsoAskedException.Retryable"/> <see langword="false"/>
    /// whatever its type, and a message that says so (except on <see cref="NotFoundException"/>, whose search is gone).
    /// Call <see cref="WaitForSearchAsync"/> with that ID to keep
    /// waiting; don't perform the search again, which would create and charge a second one.
    /// </para>
    /// </remarks>
    /// <example>
    /// <code language="csharp">
    /// using AlsoAsked;
    ///
    /// var client = AlsoAskedClient.FromEnvironmentVariables();
    /// var search = await client.PerformSearchAsync(
    ///     ["When to plant out broad beans?", "How to grow broad beans?", "When to harvest broad beans?"],
    ///     new SearchOptions
    ///     {
    ///         Language = Language.En,
    ///         Region = Region.Gb,
    ///         Depth = 3,
    ///         Fresh = false,
    ///         NotifyWebhooks = true,
    ///         Coordinates = new Coordinates(51.5072, -0.1276),
    ///         IdempotencyKey = client.NewIdempotencyKey(),
    ///     }
    /// );
    ///
    /// foreach (var query in search.Queries)
    /// {
    ///     Console.WriteLine($"{query.Term}: {query.Status}");
    ///     if (query.IsSuccess)
    ///     {
    ///         foreach (var result in query.ResultsDepthFirst())
    ///         {
    ///             Console.WriteLine($"  {result.Question}");
    ///         }
    ///     }
    /// }
    /// </code>
    /// </example>
    /// <param name="terms">
    /// The terms, in order, sent as given. Send trimmed terms: a term repeated exactly is refused with
    /// <see cref="ValidationException"/>, and the server trims each term and merges those that then become equal, so
    /// there can be fewer queries than terms.
    /// </param>
    /// <param name="options">The search options, or <see langword="null"/> for the server defaults.</param>
    /// <param name="waitTimeout">
    /// The overall limit of the call, reading the final body included, as a <see cref="TimeSpan"/>. When
    /// <see langword="null"/>, 20 minutes.
    /// </param>
    /// <param name="cancellationToken">Cancels the call; it doesn't stop or refund the search.</param>
    /// <param name="requestTimeout">
    /// The per-call limit per attempt, covering connecting, response headers and reading the body, as a
    /// <see cref="TimeSpan"/>; when <see langword="null"/>, the client's <see cref="AlsoAskedClientOptions.RequestTimeout"/> or its default.
    /// </param>
    /// <param name="maxRetries">
    /// The per-call number of retries after no response, a 5xx or a 429; when <see langword="null"/>, the client's
    /// <see cref="AlsoAskedClientOptions.MaxRetries"/>. Zero turns retries off.
    /// </param>
    /// <param name="maxRetryWait">
    /// The per-call longest 429 <c>Retry-After</c> wait, as a <see cref="TimeSpan"/>; when <see langword="null"/>, the
    /// client's <see cref="AlsoAskedClientOptions.MaxRetryWait"/>.
    /// </param>
    /// <returns>The complete search, whose queries may still include errored terms.</returns>
    /// <exception cref="SearchOutcomeUnknownException">The search may exist; resend with its key.</exception>
    /// <exception cref="SearchWaitTimeoutException">The search is still running when the wait ends.</exception>
    [SuppressMessage(
        "Design",
        "CA1068:CancellationToken parameters must come last",
        Justification = "The contract places the per-call overrides after the cancellation token."
    )]
    public Task<Search> PerformSearchAsync(
        IReadOnlyList<string> terms,
        SearchOptions? options = null,
        TimeSpan? waitTimeout = null,
        CancellationToken cancellationToken = default,
        TimeSpan? requestTimeout = null,
        int? maxRetries = null,
        TimeSpan? maxRetryWait = null
    ) =>
        PerformOrStartAsync(
            terms,
            options,
            waitTimeout,
            wait: true,
            requestTimeout,
            maxRetries,
            maxRetryWait,
            cancellationToken
        );

    /// <summary>
    /// Starts a search and returns at once, before it is complete. Costs one credit per unique term without stored
    /// results at depth 1 or 2 and four at depth 3, and <see cref="SearchOptions.Fresh"/> charges every term; on the
    /// sandbox every term costs sandbox credits, and terms that become equal after the server's trimming count once;
    /// identical terms are refused with <see cref="ValidationException"/>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Get the outcome from a webhook or <see cref="WaitForSearchAsync"/>. When no usable response arrives, the
    /// search may have been created and charged; the call throws <see cref="SearchOutcomeUnknownException"/>. To get
    /// it without paying twice, call <c>PerformSearchAsync(terms, new SearchOptions { IdempotencyKey = "..." })</c>
    /// again with the same terms in the same order and the same options, setting
    /// <see cref="SearchOptions.IdempotencyKey"/> to the exception's key, before its
    /// <see cref="SearchOutcomeUnknownException.RetryBefore"/>.
    /// </para>
    /// <para>
    /// Under the defaults, a call can block for up to 167 seconds (about 2.8 minutes) before the last response
    /// headers arrive, over every retry. Reading a large body adds time beyond the response headers: each 30-second gap without bytes fails,
    /// and each attempt's timeout and the cancellation token bound the whole exchange.
    /// </para>
    /// </remarks>
    /// <example>
    /// <code language="csharp">
    /// using AlsoAsked;
    ///
    /// var client = AlsoAskedClient.FromEnvironmentVariables();
    /// var pending = await client.StartSearchAsync(["When to plant out broad beans?"]);
    /// Console.WriteLine($"Started {pending.Id}");
    ///
    /// var search = await client.WaitForSearchAsync(pending.Id, waitTimeout: TimeSpan.FromMinutes(2));
    /// Console.WriteLine($"{search.Id}: {search.Status}");
    /// </code>
    /// </example>
    /// <param name="terms">The terms, in order. Send trimmed terms.</param>
    /// <param name="options">The search options, or <see langword="null"/> for the server defaults.</param>
    /// <param name="cancellationToken">Cancels the call; it doesn't stop or refund the search.</param>
    /// <param name="requestTimeout">
    /// The per-call limit per attempt, covering connecting, response headers and reading the body, as a
    /// <see cref="TimeSpan"/>; when <see langword="null"/>, the client's <see cref="AlsoAskedClientOptions.RequestTimeout"/> or its default.
    /// </param>
    /// <param name="maxRetries">
    /// The per-call number of retries after no response, a 5xx or a 429; when <see langword="null"/>, the client's
    /// <see cref="AlsoAskedClientOptions.MaxRetries"/>. Zero turns retries off.
    /// </param>
    /// <param name="maxRetryWait">
    /// The per-call longest 429 <c>Retry-After</c> wait, as a <see cref="TimeSpan"/>; when <see langword="null"/>, the
    /// client's <see cref="AlsoAskedClientOptions.MaxRetryWait"/>.
    /// </param>
    /// <returns>The search as created, not yet complete.</returns>
    /// <exception cref="SearchOutcomeUnknownException">The search may exist; resend with its key.</exception>
    [SuppressMessage(
        "Design",
        "CA1068:CancellationToken parameters must come last",
        Justification = "The contract places the per-call overrides after the cancellation token."
    )]
    public Task<Search> StartSearchAsync(
        IReadOnlyList<string> terms,
        SearchOptions? options = null,
        CancellationToken cancellationToken = default,
        TimeSpan? requestTimeout = null,
        int? maxRetries = null,
        TimeSpan? maxRetryWait = null
    ) =>
        PerformOrStartAsync(
            terms,
            options,
            null,
            wait: false,
            requestTimeout,
            maxRetries,
            maxRetryWait,
            cancellationToken
        );

    /// <summary>
    /// Waits until an existing search is complete. It typically takes 15 to 30 seconds and can block for up to 20
    /// minutes.
    /// </summary>
    /// <remarks>
    /// Under the defaults, the whole call is bounded by <paramref name="waitTimeout"/> at 1200 seconds (about 20.0
    /// minutes), and each poll can block for up to 152 seconds (about 2.5 minutes) before its last response headers
    /// arrive. Reading a large body adds time beyond the response headers: each 30-second gap without bytes fails,
    /// and each attempt's timeout, <paramref name="waitTimeout"/> and the cancellation token bound the whole exchange.
    /// </remarks>
    /// <example>
    /// <code language="csharp">
    /// using AlsoAsked;
    ///
    /// var client = AlsoAskedClient.FromEnvironmentVariables();
    /// var search = await client.StartSearchAsync(["When to plant out broad beans?"]);
    ///
    /// try
    /// {
    ///     // Production: leave waitTimeout at its default of 20 minutes. Zero reads the search once, then throws if it is
    ///     // still running.
    ///     search = await client.WaitForSearchAsync(search.Id, waitTimeout: TimeSpan.Zero);
    /// }
    /// catch (SearchWaitTimeoutException e) when (e.SearchId is not null)
    /// {
    ///     Console.WriteLine($"Still running: {e.SearchId}");
    ///     search = await client.WaitForSearchAsync(e.SearchId);
    /// }
    /// Console.WriteLine($"Search {search.Id}: {search.Status} (complete: {search.IsComplete})");
    /// </code>
    /// </example>
    /// <param name="searchId">The search ID: ASCII letters and digits.</param>
    /// <param name="waitTimeout">
    /// The overall limit of the call, reading the final body included, as a <see cref="TimeSpan"/>. When
    /// <see langword="null"/>, 20 minutes.
    /// </param>
    /// <param name="cancellationToken">Cancels the wait; it doesn't stop or refund the search.</param>
    /// <param name="requestTimeout">
    /// The per-call limit per attempt, covering connecting, response headers and reading the body, as a
    /// <see cref="TimeSpan"/>; when <see langword="null"/>, the client's <see cref="AlsoAskedClientOptions.RequestTimeout"/> or its default.
    /// </param>
    /// <param name="maxRetries">
    /// The per-call number of retries after no response, a 5xx or a 429; when <see langword="null"/>, the client's
    /// <see cref="AlsoAskedClientOptions.MaxRetries"/>. Zero turns retries off.
    /// </param>
    /// <param name="maxRetryWait">
    /// The per-call longest 429 <c>Retry-After</c> wait, as a <see cref="TimeSpan"/>; when <see langword="null"/>, the
    /// client's <see cref="AlsoAskedClientOptions.MaxRetryWait"/>.
    /// </param>
    /// <returns>The complete search.</returns>
    /// <exception cref="SearchWaitTimeoutException">
    /// The search is still running; call <see cref="WaitForSearchAsync"/> again, don't perform it again.
    /// </exception>
    /// <exception cref="SearchDeletedException">The search was deleted.</exception>
    /// <exception cref="NotFoundException">The search isn't in the search history.</exception>
    [SuppressMessage(
        "Design",
        "CA1068:CancellationToken parameters must come last",
        Justification = "The contract places the per-call overrides after the cancellation token."
    )]
    public async Task<Search> WaitForSearchAsync(
        string searchId,
        TimeSpan? waitTimeout = null,
        CancellationToken cancellationToken = default,
        TimeSpan? requestTimeout = null,
        int? maxRetries = null,
        TimeSpan? maxRetryWait = null
    )
    {
        var valid = Arguments.SearchId(searchId);
        var limit = Arguments.WaitTimeout(waitTimeout);
        var overrides = CallOverrides.Create(requestTimeout, maxRetries, maxRetryWait);
        var state = SearchState.Resume(valid, seams.Time.GetUtcNow());
        var bound = new Bound(limit ?? config.WaitTimeout, seams.Time);
        return await WaitAsync(
                valid,
                state,
                bound,
                pollFirstAtOnce: true,
                overrides,
                cancellationToken
            )
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Iterates the whole search history, newest first, deleted searches included. Items carry no response metadata;
    /// to pace a large walk, use <see cref="ListSearchesAsync"/>, whose page carries the rate limit.
    /// </summary>
    /// <remarks>
    /// <inheritdoc cref="GetAccountAsync" path="/remarks"/>
    /// <para>The same bound applies to each page request of the iteration.</para>
    /// </remarks>
    /// <example>
    /// <code language="csharp">
    /// using AlsoAsked;
    ///
    /// // Production: leave MaxRetryWait at its default; zero throws at the first rate limit to show the resume below.
    /// var clientOptions = new AlsoAskedClientOptions { MaxRetryWait = TimeSpan.Zero };
    /// var client = AlsoAskedClient.FromEnvironmentVariables(clientOptions);
    /// var seen = new HashSet&lt;string&gt;(StringComparer.Ordinal);
    /// var page = 1;
    /// var finished = false;
    ///
    /// while (!finished)
    /// {
    ///     try
    ///     {
    ///         await foreach (var summary in client.IterateSearchesAsync(page: page, count: 2))
    ///         {
    ///             if (seen.Add(summary.Id))
    ///             {
    ///                 Console.WriteLine(
    ///                     $"{summary.Id}: {(summary.Deleted ? "deleted" : summary.Status)}"
    ///                 );
    ///             }
    ///         }
    ///         finished = true;
    ///     }
    ///     catch (RateLimitException e) when (e.Page is not null)
    ///     {
    ///         var wait = e.RetryAfter ?? TimeSpan.FromSeconds(1);
    ///         Console.WriteLine($"Rate limited; retry after {wait.TotalSeconds} seconds");
    ///         await Task.Delay(wait);
    ///         page = e.Page.Value;
    ///     }
    /// }
    /// </code>
    /// </example>
    /// <param name="page">The page to start from, for resuming after a <see cref="RateLimitException"/>.</param>
    /// <param name="count">The searches per request, 1 to 100. When <see langword="null"/>, 100.</param>
    /// <param name="cancellationToken">Cancels the iteration.</param>
    /// <param name="requestTimeout">
    /// The per-call limit per attempt, covering connecting, response headers and reading the body, as a
    /// <see cref="TimeSpan"/>; when <see langword="null"/>, the client's <see cref="AlsoAskedClientOptions.RequestTimeout"/> or its default.
    /// </param>
    /// <param name="maxRetries">
    /// The per-call number of retries after no response, a 5xx or a 429; when <see langword="null"/>, the client's
    /// <see cref="AlsoAskedClientOptions.MaxRetries"/>. Zero turns retries off.
    /// </param>
    /// <param name="maxRetryWait">
    /// The per-call longest 429 <c>Retry-After</c> wait, as a <see cref="TimeSpan"/>; when <see langword="null"/>, the
    /// client's <see cref="AlsoAskedClientOptions.MaxRetryWait"/>.
    /// </param>
    /// <returns>The searches.</returns>
    /// <exception cref="RateLimitException">
    /// A 429 asked for a wait beyond <see cref="AlsoAskedClientOptions.MaxRetryWait"/>; its
    /// <see cref="RateLimitException.Page"/> is the page to resume from.
    /// </exception>
    [SuppressMessage(
        "Design",
        "CA1068:CancellationToken parameters must come last",
        Justification = "The contract places the per-call overrides after the cancellation token."
    )]
    public IAsyncEnumerable<SearchSummary> IterateSearchesAsync(
        int? page = null,
        int? count = null,
        CancellationToken cancellationToken = default,
        TimeSpan? requestTimeout = null,
        int? maxRetries = null,
        TimeSpan? maxRetryWait = null
    )
    {
        var overrides = CallOverrides.Create(requestTimeout, maxRetries, maxRetryWait);
        return WalkSearchesAsync(
            page ?? 1,
            count ?? Defaults.IterateSearchesCount,
            overrides,
            cancellationToken
        );
    }

    /// <summary>
    /// Creates a new idempotency key, a UUID v4 from the operating system's secure random generator, so you can store
    /// it before the call. It sends nothing.
    /// </summary>
    /// <example>
    /// <code language="csharp">
    /// using AlsoAsked;
    ///
    /// var client = AlsoAskedClient.FromEnvironmentVariables();
    /// string[] terms = ["When to plant out broad beans?"];
    ///
    /// // Once, when you create the job. Store it with the job.
    /// var key = client.NewIdempotencyKey();
    ///
    /// // Each time the job runs. A repeat returns the search the key created and doesn't charge again.
    /// var search = await client.PerformSearchAsync(terms, new SearchOptions { IdempotencyKey = key });
    /// Console.WriteLine($"Search {search.Id}: {search.Status}");
    /// </code>
    /// </example>
    /// <returns>The key.</returns>
    [SuppressMessage(
        "Performance",
        "CA1822:Mark members as static",
        Justification = "On the client by contract in every SDK."
    )]
    public string NewIdempotencyKey()
    {
        return Arguments.IdempotencyKey(seams.NewKey());
    }

    private static AlsoAskedClientOptions Copy(AlsoAskedClientOptions source) =>
        new()
        {
            Environment = source.Environment,
            BaseUrl = source.BaseUrl,
            RequestTimeout = source.RequestTimeout,
            MaxRetries = source.MaxRetries,
            MaxRetryWait = source.MaxRetryWait,
            HttpClient = source.HttpClient,
            UserAgentSuffix = source.UserAgentSuffix,
            Logger = source.Logger,
        };

    [SuppressMessage(
        "Reliability",
        "CA2000:Dispose objects before losing scope",
        Justification = "The shared client lives for the whole process, and its handler with it."
    )]
    [SuppressMessage(
        "Security",
        "CA5399:HttpClient is created without enabling CheckCertificateRevocationList",
        Justification = "TLS trust comes from the HTTP stack's defaults (CONTRACT.md, Configuration and secrets); inject an HttpClient to change it."
    )]
    private static HttpClient CreateSharedClient()
    {
#if NET6_0_OR_GREATER
        var handler = new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            PooledConnectionLifetime = TimeSpan.FromMinutes(2),
            AutomaticDecompression = DecompressionMethods.All,
        };
#else
        var handler = new HttpClientHandler
        {
            AllowAutoRedirect = false,
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate,
        };
        try
        {
            // .NET Framework limits a server to two connections, except on loopback, so two slow searches would hold
            // up every other call to the API.
            handler.MaxConnectionsPerServer = int.MaxValue;
        }
        catch (PlatformNotSupportedException)
        {
            // .NET Framework before 4.7.1 has no such setting; the default stays.
        }
#endif
        return new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
    }

    private async Task<Outcome> SendAsync(
        string method,
        string path,
        string query = "",
        int? iteratorPage = null,
        CallOverrides overrides = default,
        CancellationToken cancellationToken = default
    )
    {
        cancellationToken.ThrowIfCancellationRequested();
        var timeout = overrides.RequestTimeout ?? config.OtherRequestTimeout;
        return await loop.RequestAsync(
                new RequestSpec
                {
                    Method = method,
                    Path = path,
                    Query = query,
                    IteratorPage = iteratorPage,
                    RequestTimeout = timeout,
                    TimeoutIsDefault =
                        overrides.RequestTimeout is null && config.RequestTimeout is null,
                    MaxRetries = overrides.MaxRetries ?? config.MaxRetries,
                    MaxRetryWait = overrides.MaxRetryWait ?? config.MaxRetryWait,
                    CancellationToken = cancellationToken,
                }
            )
            .ConfigureAwait(false);
    }

    private async Task<Search> PerformOrStartAsync(
        IReadOnlyList<string> terms,
        SearchOptions? options,
        TimeSpan? waitTimeout,
        bool wait,
        TimeSpan? requestTimeout,
        int? maxRetries,
        TimeSpan? maxRetryWait,
        CancellationToken cancellationToken
    )
    {
        var values = Arguments.Terms(terms);
        var overrides = CallOverrides.Create(requestTimeout, maxRetries, maxRetryWait);
        var given = options ?? new SearchOptions();
        var key = given.IdempotencyKey is null
            ? NewIdempotencyKey()
            : Arguments.IdempotencyKey(given.IdempotencyKey);
        var coordinates = Arguments.Coordinates(given.Coordinates);
        var waitLimit = wait ? Arguments.WaitTimeout(waitTimeout) : null;
        var copy = given.CopyWithoutKey();
        copy.Coordinates = coordinates;
        var state = SearchState.Start(
            key,
            SearchFlow.InputsOf(values, copy),
            seams.Time.GetUtcNow(),
            !wait || values.Count > 1,
            wait
        );
        var bound = new Bound(waitLimit ?? config.WaitTimeout, seams.Time);
        var outcome = await loop.RequestAsync(
                PostSearchRequest(
                    values,
                    copy,
                    key,
                    state,
                    bound,
                    wait,
                    overrides,
                    cancellationToken
                )
            )
            .ConfigureAwait(false);
        var (search, finished) = SearchFlow.StartedSearch(errors, outcome, state, wait);
        if (finished)
        {
            return search;
        }

        return await WaitAsync(
                search.Id,
                state,
                bound,
                pollFirstAtOnce: false,
                overrides,
                cancellationToken
            )
            .ConfigureAwait(false);
    }

    private RequestSpec PostSearchRequest(
        IReadOnlyList<string> values,
        SearchOptions copy,
        string key,
        SearchState state,
        Bound bound,
        bool wait,
        CallOverrides overrides,
        CancellationToken cancellationToken
    ) =>
        new()
        {
            Method = "POST",
            Path = "/search",
            Body = asynchronous => SearchFlow.WriteBody(values, copy, asynchronous),
            IdempotencyKeyHeader = key,
            MetaIdempotencyKey = key,
            Search = SearchCall.Post(
                state,
                SearchFlow.AsyncDecider(bound),
                wait ? null : new Bound(Defaults.StartSearchConflictBudget, seams.Time)
            ),
            // startSearch has no wait bound of its own (CONTRACT.md, "Retries, timeouts and deadlines").
            WaitBound = wait ? bound : null,
            CancellationToken = cancellationToken,
            RequestTimeout = overrides.RequestTimeout
                ?? (
                    wait && values.Count == 1
                        ? config.SyncPostRequestTimeout
                        : config.OtherRequestTimeout
                ),
            TimeoutIsDefault = overrides.RequestTimeout is null && config.RequestTimeout is null,
            MaxRetries = overrides.MaxRetries ?? config.MaxRetries,
            MaxRetryWait = overrides.MaxRetryWait ?? config.MaxRetryWait,
        };

    private async Task<Search> WaitAsync(
        string searchId,
        SearchState state,
        Bound bound,
        bool pollFirstAtOnce,
        CallOverrides overrides,
        CancellationToken cancellationToken
    )
    {
        var pollIndex = 0;
        var first = pollFirstAtOnce;
        while (true)
        {
            double gap = 0;
            var atOnce = first;
            if (first)
            {
                first = false;
            }
            else
            {
                gap =
                    pollIndex < Defaults.PollGaps.Count
                        ? Defaults.PollGaps[pollIndex]
                        : Defaults.PollInterval;
                pollIndex++;
            }

            // The first poll of a wait is sent at once, even when the wait timeout is zero.
            if (!atOnce)
            {
                var (sleep, cut) = Policy.BoundedDelay(gap, [bound]);
                await TimeProviderDelay
                    .DelayAsync(seams.Time, sleep, cancellationToken)
                    .ConfigureAwait(false);
                if (cut)
                {
                    throw SearchFlow.WaitTimedOut(errors, state, searchId);
                }
            }

            // waitForSearch's first GET waits for its headers as long as any request; later polls stop at the bound.
            var configured = overrides.RequestTimeout ?? config.OtherRequestTimeout;
            var outcome = await loop.RequestAsync(
                    new RequestSpec
                    {
                        Method = "GET",
                        Path = Paths.Search(searchId),
                        RequestTimeout = atOnce
                            ? configured
                            : Math.Min(configured, bound.Remaining()),
                        TimeoutIsDefault = false,
                        MaxRetries = overrides.MaxRetries ?? config.MaxRetries,
                        MaxRetryWait = overrides.MaxRetryWait ?? config.MaxRetryWait,
                        Search = SearchCall.PollOf(state),
                        MetaIdempotencyKey = state.IdempotencyKey,
                        WaitBound = bound,
                        FirstAttemptAtOnce = atOnce,
                        CancellationToken = cancellationToken,
                    }
                )
                .ConfigureAwait(false);
            var completed = SearchFlow.PolledSearch(errors, outcome, state);
            if (completed is not null)
            {
                return completed;
            }
        }
    }

    private async IAsyncEnumerable<SearchSummary> WalkSearchesAsync(
        int firstPage,
        int count,
        CallOverrides overrides,
        [EnumeratorCancellation] CancellationToken cancellationToken
    )
    {
        var page = firstPage;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var more = true;
        while (more)
        {
            var result = await ListPageAsync(
                    page,
                    count,
                    iterating: true,
                    overrides,
                    cancellationToken
                )
                .ConfigureAwait(false);

            foreach (var item in result.Results)
            {
                if (seen.Add(item.Id))
                {
                    yield return item;
                }
            }

            more = result.Results.Count > 0 && result.Results.Count >= count;
            page++;
        }
    }
}
