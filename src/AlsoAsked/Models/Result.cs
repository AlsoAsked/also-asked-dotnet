using System.Collections.Generic;

namespace AlsoAsked;

/// <summary>One question in a search's results, with its child results.</summary>
public sealed class Result
{
    internal Result() { }

    /// <summary>Gets the question.</summary>
    public string Question { get; internal init; } = string.Empty;

    /// <summary>Gets the question's position in the tree: one index per level, from the top.</summary>
    public IReadOnlyList<int> Position { get; internal init; } = [];

    /// <summary>Gets the answer excerpt, or <see langword="null"/> when there is none.</summary>
    public string? AnswerExcerpt { get; internal init; }

    /// <summary>Gets the address of the answer's page, or <see langword="null"/>.</summary>
    public string? AnswerHref { get; internal init; }

    /// <summary>Gets the title of the answer's page, or <see langword="null"/>.</summary>
    public string? AnswerPageTitle { get; internal init; }

    /// <summary>Gets whether the answer is an AI overview.</summary>
    public bool AiOverview { get; internal init; }

    /// <summary>Gets the addresses the AI overview cites; empty when there are none.</summary>
    public IReadOnlyList<string> AiOverviewHrefs { get; internal init; } = [];

    /// <summary>Gets the titles of the pages the AI overview cites; empty when there are none.</summary>
    public IReadOnlyList<string> AiOverviewPageTitles { get; internal init; } = [];

    /// <summary>Gets the child results; empty at the deepest level.</summary>
    public IReadOnlyList<Result> Results { get; internal init; } = [];

    /// <summary>Returns this result and every result below it, depth first in pre-order, so one loop prints every question.</summary>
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
    public IEnumerable<Result> ResultsDepthFirst() => Flatten(Results);

    internal static IEnumerable<Result> Flatten(IReadOnlyList<Result> results)
    {
        foreach (var result in results)
        {
            yield return result;
            foreach (var descendant in result.ResultsDepthFirst())
            {
                yield return descendant;
            }
        }
    }
}
