using System.Collections.Generic;

namespace AlsoAsked;

/// <summary>
/// The terms and options a search was sent with, as carried by <see cref="SearchOutcomeUnknownException"/>. Never
/// holds headers.
/// </summary>
public sealed class SearchInputs
{
    internal SearchInputs(IReadOnlyList<string> terms, SearchOptions options)
    {
        Terms = terms;
        Options = options;
    }

    /// <summary>Gets the terms as sent, in order.</summary>
    public IReadOnlyList<string> Terms { get; }

    /// <summary>
    /// Gets a copy of the options as sent, with <see cref="SearchOptions.IdempotencyKey"/> set to the key used.
    /// </summary>
    public SearchOptions Options { get; }
}
