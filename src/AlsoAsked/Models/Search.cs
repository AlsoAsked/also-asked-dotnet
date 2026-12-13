using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace AlsoAsked;

/// <summary>A search, with its queries and results.</summary>
public sealed class Search
{
    internal Search() { }

    /// <summary>Gets the search ID.</summary>
    public string Id { get; internal init; } = string.Empty;

    /// <summary>Gets the language code, a <see cref="AlsoAsked.Language"/> value, or <see langword="null"/> for a deleted search.</summary>
    public string? Language { get; internal init; }

    /// <summary>Gets the region code, a <see cref="AlsoAsked.Region"/> value, or <see langword="null"/> for a deleted search.</summary>
    public string? Region { get; internal init; }

    /// <summary>Gets the location searched from, or <see langword="null"/> when the search had none.</summary>
    public Coordinates? Coordinates { get; internal init; }

    /// <summary>Gets the status, a <see cref="SearchStatus"/> value, or <see langword="null"/> for a deleted search; a value this version doesn't know is kept as sent.</summary>
    public string? Status { get; internal init; }

    /// <summary>Gets whether the search was deleted.</summary>
    public bool Deleted { get; internal init; }

    /// <summary>Gets the depth searched, or <see langword="null"/> for a deleted search.</summary>
    public int? Depth { get; internal init; }

    /// <summary>Gets whether stored results were used, or <see langword="null"/> when unknown.</summary>
    public bool? Cached { get; internal init; }

    /// <summary>Gets when the search was created.</summary>
    public DateTimeOffset CreatedAt { get; internal init; }

    /// <summary>Gets when the search last changed; for a deleted search, the deletion time.</summary>
    public DateTimeOffset UpdatedAt { get; internal init; }

    /// <summary>Gets when the stored results were fetched, or <see langword="null"/>.</summary>
    public DateTimeOffset? CachedAt { get; internal init; }

    /// <summary>Gets one query per term, in order; empty while the search runs and for a deleted search. Terms can merge, so match by <see cref="Query.Term"/>.</summary>
    public IReadOnlyList<Query> Queries { get; internal init; } = [];

    /// <summary>Gets the response metadata, or <see langword="null"/> for a search parsed from a webhook event.</summary>
    [JsonIgnore]
    public ResponseMeta? Meta { get; internal init; }

    /// <summary>Gets whether the search is complete: its status is success, no results or error, or, for a status this version doesn't know, the server sent its queries.</summary>
    /// <example>
    /// <code language="csharp">
    /// using AlsoAsked;
    ///
    /// using var client = AlsoAskedClient.FromEnvironmentVariables();
    /// var search = await client.GetSearchAsync("9J1VrsN0ku2E6xW8M5Xh3zylpfZgIcba");
    ///
    /// if (search.IsDeleted)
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
    public bool IsComplete =>
        Status switch
        {
            SearchStatus.Success or SearchStatus.NoResults or SearchStatus.Error => true,
            SearchStatus.Queueing
            or SearchStatus.Pending
            or SearchStatus.Running
            or SearchStatus.Fetching => false,
            _ => QueriesPresent,
        };

    /// <summary>Gets whether the search was deleted.</summary>
    /// <example>
    /// <code language="csharp">
    /// using AlsoAsked;
    ///
    /// using var client = AlsoAskedClient.FromEnvironmentVariables();
    /// var search = await client.GetSearchAsync("9J1VrsN0ku2E6xW8M5Xh3zylpfZgIcba");
    ///
    /// if (search.IsDeleted)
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
    public bool IsDeleted => Deleted;

    /// <summary>Returns every result of every query, depth first in pre-order, so one loop prints every question.</summary>
    /// <example>
    /// <code language="csharp">
    /// using AlsoAsked;
    ///
    /// using var client = AlsoAskedClient.FromEnvironmentVariables();
    /// var search = await client.GetSearchAsync("9J1VrsN0ku2E6xW8M5Xh3zylpfZgIcba");
    ///
    /// if (search.IsDeleted)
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
    /// <returns>The results.</returns>
    public IEnumerable<Result> ResultsDepthFirst()
    {
        foreach (var query in Queries)
        {
            foreach (var result in query.ResultsDepthFirst())
            {
                yield return result;
            }
        }
    }

    /// <summary>Gets a value indicating whether the wire <c>queries</c> was non-null, which <see cref="IsComplete"/> reads for an unknown status.</summary>
    internal bool QueriesPresent { get; init; }

    internal Search WithMeta(ResponseMeta? meta) =>
        new()
        {
            Id = Id,
            Language = Language,
            Region = Region,
            Coordinates = Coordinates,
            Status = Status,
            Deleted = Deleted,
            Depth = Depth,
            Cached = Cached,
            CreatedAt = CreatedAt,
            UpdatedAt = UpdatedAt,
            CachedAt = CachedAt,
            Queries = Queries,
            QueriesPresent = QueriesPresent,
            Meta = meta,
        };
}
