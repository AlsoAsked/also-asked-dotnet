using System.Collections.Generic;

namespace AlsoAsked;

/// <summary>
/// The terms and options a search was sent with, as carried by <see cref="SearchOutcomeUnknownException"/>. Never
/// holds headers.
/// </summary>
public sealed class SearchInputs
{
    private readonly SearchOptions options;

    internal SearchInputs(IReadOnlyList<string> terms, SearchOptions options)
    {
        Terms = terms;
        this.options = options;
    }

    /// <summary>Gets the terms as sent, in order.</summary>
    public IReadOnlyList<string> Terms { get; }

    /// <summary>
    /// Gets a copy of the options as sent, without <see cref="SearchOptions.IdempotencyKey"/>: the key is the
    /// exception's own <see cref="SearchOutcomeUnknownException.IdempotencyKey"/>. Each get returns a new copy, so
    /// changing it leaves these inputs as they were.
    /// </summary>
    public SearchOptions Options => options.CopyWithoutKey();
}
