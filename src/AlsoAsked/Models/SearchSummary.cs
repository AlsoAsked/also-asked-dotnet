using System;
using System.Collections.Generic;

namespace AlsoAsked;

/// <summary>A search in the search history, without results. The API reference calls this schema <c>Search</c>.</summary>
public sealed class SearchSummary
{
    internal SearchSummary() { }

    /// <summary>Gets the search ID.</summary>
    public string Id { get; internal init; } = string.Empty;

    /// <summary>Gets the language code, or <see langword="null"/> for a deleted search.</summary>
    public string? Language { get; internal init; }

    /// <summary>Gets the region code, or <see langword="null"/> for a deleted search.</summary>
    public string? Region { get; internal init; }

    /// <summary>Gets the location searched from, or <see langword="null"/>.</summary>
    public Coordinates? Coordinates { get; internal init; }

    /// <summary>Gets the status, a <see cref="SearchStatus"/> value, or <see langword="null"/> for a deleted search.</summary>
    public string? Status { get; internal init; }

    /// <summary>Gets whether the search was deleted.</summary>
    public bool Deleted { get; internal init; }

    /// <summary>Gets the depth searched, or <see langword="null"/> for a deleted search.</summary>
    public int? Depth { get; internal init; }

    /// <summary>Gets whether stored results were used, or <see langword="null"/> when unknown.</summary>
    public bool? Cached { get; internal init; }

    /// <summary>Gets when the search was created.</summary>
    public DateTimeOffset CreatedAt { get; internal init; }

    /// <summary>Gets when the search last changed.</summary>
    public DateTimeOffset UpdatedAt { get; internal init; }

    /// <summary>Gets when the stored results were fetched, or <see langword="null"/>.</summary>
    public DateTimeOffset? CachedAt { get; internal init; }

    /// <summary>Gets the terms, in order; empty for a deleted search.</summary>
    public IReadOnlyList<string> Terms { get; internal init; } = [];

    /// <summary>Gets whether the search was deleted.</summary>
    public bool IsDeleted => throw new NotImplementedException();
}
