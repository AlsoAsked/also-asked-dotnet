// snippet:start list_searches op.listSearches helper.SearchSummary.isDeleted
using AlsoAsked;

using var client = AlsoAskedClient.FromEnvironmentVariables();
var page = await client.ListSearchesAsync(page: 1, count: 4);

foreach (var summary in page.Results)
{
    if (summary.IsDeleted)
    {
        Console.WriteLine($"{summary.Id}: deleted");
    }
    else
    {
        Console.WriteLine($"{summary.Id}: {summary.Status} {string.Join(", ", summary.Terms)}");
    }
}
Console.WriteLine($"Page {page.Page} of {page.Total} searches");
if (page.Meta.RateLimit is { } rateLimit)
{
    Console.WriteLine($"Rate limit remaining: {rateLimit.Remaining}");
}
// snippet:end
