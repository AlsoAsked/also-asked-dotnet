using System;
using System.Collections.Generic;
using System.Threading;
using AlsoAsked.Internal.Http;

namespace AlsoAsked.Internal.Requests;

/// <summary>The facts that identify a request in an error message.</summary>
internal sealed class RequestIdentity
{
    internal IReadOnlyList<string> RequestIds { get; init; } = [];

    internal IReadOnlyList<string> RayIds { get; init; } = [];

    internal string Method { get; init; } = string.Empty;

    internal string Path { get; init; } = string.Empty;

    internal DateTimeOffset? LastResponseAt { get; init; }

    internal DateTimeOffset? LastAttemptAt { get; init; }
}

/// <summary>A successful response, its metadata and the exchange that got it.</summary>
internal sealed class Outcome
{
    internal Outcome(Reply reply, ResponseMeta meta, Exchange exchange)
    {
        Reply = reply;
        Meta = meta;
        Exchange = exchange;
    }

    internal Reply Reply { get; }

    internal ResponseMeta Meta { get; }

    internal Exchange Exchange { get; }
}

/// <summary>The unresolved search POST of an exchange: its state and the key it sent.</summary>
internal sealed class PendingPost
{
    internal PendingPost(SearchState state, string key)
    {
        State = state;
        Key = key;
    }

    internal SearchState State { get; }

    internal string Key { get; }
}

/// <summary>The state one search call keeps across its POST and its wait.</summary>
internal sealed class SearchState
{
    private SearchState(
        string? idempotencyKey,
        SearchInputs searchInputs,
        DateTimeOffset firstSentAt,
        bool asyncFirst,
        string? searchId
    )
    {
        IdempotencyKey = idempotencyKey;
        SearchInputs = searchInputs;
        FirstSentAt = firstSentAt;
        AsyncFirst = asyncFirst;
        SearchId = searchId;
    }

    /// <summary>Gets the key the POST sent; null for a wait on a search the caller already has.</summary>
    internal string? IdempotencyKey { get; }

    internal SearchInputs SearchInputs { get; }

    internal DateTimeOffset FirstSentAt { get; }

    /// <summary>Gets a value indicating whether the first POST asks for <c>async: true</c>.</summary>
    internal bool AsyncFirst { get; }

    internal string? SearchId { get; private set; }

    /// <summary>Gets a value indicating whether the POST's outcome is unknown: the server may have the search.</summary>
    internal bool Ambiguous { get; private set; }

    /// <summary>Gets a value indicating whether the 409 budget ran out.</summary>
    internal bool ConflictBudgetExhausted { get; private set; }

    /// <summary>Gets a value indicating whether the server replayed the POST.</summary>
    internal bool Replayed { get; private set; }

    internal Search? LastSearch { get; private set; }

    internal ResponseMeta? LastMeta { get; private set; }

    internal RequestIdentity? LastIdentity { get; private set; }

    /// <summary>Returns the state of a call that POSTs a search.</summary>
    internal static SearchState Start(
        string idempotencyKey,
        SearchInputs inputs,
        DateTimeOffset firstSentAt,
        bool asyncFirst
    ) => new(idempotencyKey, inputs, firstSentAt, asyncFirst, null);

    /// <summary>Returns the state of a call that only waits for a search that exists.</summary>
    internal static SearchState Resume(string searchId, DateTimeOffset firstSentAt) =>
        new(null, new SearchInputs([], new SearchOptions()), firstSentAt, false, searchId);

    internal void MarkAmbiguous() => Ambiguous = true;

    internal void ExhaustConflictBudget() => ConflictBudgetExhausted = true;

    /// <summary>Records who the request was, for an error raised later.</summary>
    internal void Remember(RequestIdentity identity) => LastIdentity = identity;

    /// <summary>Records the metadata and identity of the last response, for an error raised later.</summary>
    internal void RememberResponse(ResponseMeta meta, RequestIdentity identity)
    {
        LastMeta = meta;
        LastIdentity = identity;
    }

    /// <summary>Records the search a POST created or replayed.</summary>
    internal void Started(Search search, ResponseMeta meta)
    {
        SearchId = search.Id;
        LastSearch = search;
        LastMeta = meta;
        Replayed = meta.Replayed;
    }

    /// <summary>Records the search a poll read.</summary>
    internal void Polled(Search search, ResponseMeta meta)
    {
        LastSearch = search;
        LastMeta = meta;
    }
}

/// <summary>What only a search's POST or poll needs on top of a plain request.</summary>
internal sealed class SearchCall
{
    private readonly Func<double, bool>? asyncDecider;

    private SearchCall(
        SearchState state,
        bool poll,
        Bound? conflictBound,
        Func<double, bool>? asyncDecider
    )
    {
        State = state;
        Poll = poll;
        ConflictBound = conflictBound;
        this.asyncDecider = asyncDecider;
    }

    internal SearchState State { get; }

    /// <summary>Gets a value indicating whether this is a poll of a running search.</summary>
    internal bool Poll { get; }

    /// <summary>Gets the budget for 409 responses to a <c>StartSearchAsync</c> POST.</summary>
    internal Bound? ConflictBound { get; }

    internal static SearchCall Post(
        SearchState state,
        Func<double, bool> asyncDecider,
        Bound? conflictBound
    ) => new(state, false, conflictBound, asyncDecider);

    internal static SearchCall PollOf(SearchState state) => new(state, true, null, null);

    /// <summary>Returns whether an attempt's POST asks for <c>async: true</c>.</summary>
    internal bool WantsAsync(double timeToHeaders) =>
        State.AsyncFirst || State.Ambiguous || (asyncDecider?.Invoke(timeToHeaders) ?? false);
}

/// <summary>What a caller asks the transport to send: fixed before the first attempt.</summary>
internal sealed class RequestSpec
{
    internal string Method { get; init; } = default!;

    /// <summary>Gets the path after the base URL, without the query.</summary>
    internal string Path { get; init; } = default!;

    /// <summary>Gets the query string with its leading <c>?</c>, or an empty string.</summary>
    internal string Query { get; init; } = string.Empty;

    /// <summary>Gets the JSON body writer for a POST.</summary>
    internal Func<bool, byte[]>? Body { get; init; }

    internal string? IdempotencyKey { get; init; }

    /// <summary>Gets the time to headers of each attempt, in milliseconds.</summary>
    internal double RequestTimeout { get; init; }

    /// <summary>Gets a value indicating whether <c>RequestTimeout</c> is the default.</summary>
    internal bool TimeoutIsDefault { get; init; }

    internal int MaxRetries { get; init; }

    internal double MaxRetryWait { get; init; }

    internal CancellationToken CancellationToken { get; init; }

    /// <summary>Gets the wait-timeout bound of a perform, wait or poll.</summary>
    internal Bound? WaitBound { get; init; }

    /// <summary>Gets the search POST or poll this request is, or null.</summary>
    internal SearchCall? Search { get; init; }

    /// <summary>Gets the search a DELETE removes, which a retried DELETE confirms with one GET.</summary>
    internal string? DeleteSearchId { get; init; }
}

/// <summary>One logical request's retry state, owned by the retry loop that sends the spec.</summary>
internal sealed class Exchange
{
    internal Exchange(RequestSpec spec) => Spec = spec;

    internal RequestSpec Spec { get; }

    internal List<string> RequestIds { get; } = [];

    internal List<string> RayIds { get; } = [];

    internal int AttemptNumber { get; set; }

    internal int RetryNumber { get; private set; }

    internal int ConflictAttempt { get; set; }

    /// <summary>Gets or sets a value indicating whether any earlier attempt ended with an unknown outcome.</summary>
    internal bool SawUncertainFailure { get; set; }

    internal DateTimeOffset? LastAttemptAt { get; set; }

    internal DateTimeOffset? LastResponseAt { get; set; }

    internal bool IsPost => Spec.Method == "POST";

    internal bool IsPoll => Spec.Search?.Poll == true;

    internal SearchState? SearchState => Spec.Search?.State;

    internal string? SearchId => SearchState?.SearchId;

    /// <summary>Gets the search POST whose outcome is unknown, so a failure of this request must say so.</summary>
    internal PendingPost? AmbiguousPost
    {
        get
        {
            var state = SearchState;
            var key = Spec.IdempotencyKey;
            return IsPost && state is { Ambiguous: true } && key is not null
                ? new PendingPost(state, key)
                : null;
        }
    }

    /// <summary>Returns the facts that identify this request in an error message.</summary>
    internal RequestIdentity Identity() =>
        new()
        {
            RequestIds = [.. RequestIds],
            RayIds = [.. RayIds],
            Method = Spec.Method,
            Path = Spec.Path,
            LastResponseAt = LastResponseAt,
            LastAttemptAt = LastAttemptAt,
        };

    /// <summary>Records a response's request and Ray IDs.</summary>
    internal void Record(Reply reply)
    {
        var requestId = reply.Header("X-Request-Id");
        var rayId = reply.Header("CF-Ray");
        if (!string.IsNullOrEmpty(requestId))
        {
            RequestIds.Add(requestId!);
        }

        if (!string.IsNullOrEmpty(rayId))
        {
            RayIds.Add(rayId!);
        }
    }

    /// <summary>Spends one retry; returns false, with nothing spent, when <c>MaxRetries</c> retries are used.</summary>
    internal bool UseRetry()
    {
        if (RetryNumber >= Spec.MaxRetries)
        {
            return false;
        }

        RetryNumber++;
        return true;
    }

    /// <summary>Marks a POST as having an unknown outcome: the server may have the search.</summary>
    internal void MarkAmbiguous()
    {
        if (IsPost)
        {
            SearchState?.MarkAmbiguous();
        }
    }
}
