using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace AlsoAsked;

/// <summary>One page of the search history.</summary>
public sealed class SearchPage
{
    internal SearchPage() { }

    /// <summary>Gets the searches on the page, newest first.</summary>
    public IReadOnlyList<SearchSummary> Results { get; internal init; } = [];

    /// <summary>Gets the number of searches in the history when the page was read.</summary>
    public long Total { get; internal init; }

    /// <summary>Gets the page number, from 1.</summary>
    public long Page { get; internal init; }

    /// <summary>Gets the response metadata, with the rate limit for pacing.</summary>
    [JsonIgnore]
    public ResponseMeta Meta { get; internal init; } = null!;
}
