// snippet:start iterate_searches helper.iterateSearches helper.SearchSummary.isDeleted option.maxRetryWait
using AlsoAsked;

// Production: leave MaxRetryWait at its default; zero throws at the first rate limit to show the resume below.
var clientOptions = new AlsoAskedClientOptions { MaxRetryWait = TimeSpan.Zero };
using var client = AlsoAskedClient.FromEnvironmentVariables(clientOptions);
var seen = new HashSet<string>(StringComparer.Ordinal);
var page = 1;
var finished = false;

while (!finished)
{
    try
    {
        await foreach (var summary in client.IterateSearchesAsync(page: page, count: 2))
        {
            if (seen.Add(summary.Id))
            {
                Console.WriteLine(
                    $"{summary.Id}: {(summary.IsDeleted ? "deleted" : summary.Status)}"
                );
            }
        }
        finished = true;
    }
    catch (RateLimitException e) when (e.Page is not null)
    {
        var wait = e.RetryAfter ?? TimeSpan.FromSeconds(1);
        Console.WriteLine($"Rate limited; retry after {wait.TotalSeconds} seconds");
        await Task.Delay(wait);
        page = e.Page.Value;
    }
}
// snippet:end
