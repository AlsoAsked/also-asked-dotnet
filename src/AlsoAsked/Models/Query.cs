using System;
using System.Collections.Generic;

namespace AlsoAsked;

/// <summary>One term's results in a search.</summary>
public sealed class Query
{
    internal Query() { }

    /// <summary>Gets the term as the server trimmed it. Match queries to your terms by this, trimmed the same way, not by index.</summary>
    public string Term { get; internal init; } = string.Empty;

    /// <summary>Gets the term's status, a <see cref="QueryStatus"/> value; a value this version doesn't know is kept as sent.</summary>
    public string Status { get; internal init; } = string.Empty;

    /// <summary>Gets whether the results came from a fallback language, or <see langword="null"/> when the server didn't say.</summary>
    public bool? LanguageFallback { get; internal init; }

    /// <summary>Gets whether the results came from a fallback region, or <see langword="null"/> when the server didn't say.</summary>
    public bool? RegionFallback { get; internal init; }

    /// <summary>Gets the top-level results. <see cref="Status"/> and <see cref="IsSuccess"/> are the only signals for why it is empty, and a successful query can still have none.</summary>
    public IReadOnlyList<Result> Results { get; internal init; } = [];

    /// <summary>Gets whether <see cref="Status"/> is <see cref="QueryStatus.Success"/>. It doesn't mean there is at least one result.</summary>
    /// <example>
    /// <code language="csharp">
    /// using AlsoAsked;
    ///
    /// using var client = AlsoAskedClient.FromEnvironmentVariables();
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
    public bool IsSuccess => string.Equals(Status, QueryStatus.Success, StringComparison.Ordinal);

    /// <summary>Returns every result of this query, depth first in pre-order, so one loop prints every question.</summary>
    /// <example>
    /// <code language="csharp">
    /// using AlsoAsked;
    ///
    /// using var client = AlsoAskedClient.FromEnvironmentVariables();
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
    /// <returns>The results.</returns>
    public IEnumerable<Result> ResultsDepthFirst() => Result.Flatten(Results);
}
