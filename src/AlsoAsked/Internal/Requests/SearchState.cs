using System;

namespace AlsoAsked.Internal.Requests;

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
        string? searchId,
        bool performing
    )
    {
        Performing = performing;
        IdempotencyKey = idempotencyKey;
        SearchInputs = searchInputs;
        FirstSentAt = firstSentAt;
        AsyncFirst = asyncFirst;
        SearchId = searchId;
    }

    /// <summary>Gets a value indicating whether the call is <c>PerformSearchAsync</c>, whose errors, once the search exists, can't be retried.</summary>
    internal bool Performing { get; }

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
        bool asyncFirst,
        bool performing
    ) => new(idempotencyKey, inputs, firstSentAt, asyncFirst, null, performing);

    /// <summary>Returns the state of a call that only waits for a search that exists.</summary>
    internal static SearchState Resume(string searchId, DateTimeOffset firstSentAt) =>
        new(null, new SearchInputs([], new SearchOptions()), firstSentAt, false, searchId, false);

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
