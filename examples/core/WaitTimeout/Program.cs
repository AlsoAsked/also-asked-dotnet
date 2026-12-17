// snippet:start wait_timeout op.startSearch helper.waitForSearch helper.Search.isComplete
using AlsoAsked;

var client = AlsoAskedClient.FromEnvironmentVariables();
var search = await client.StartSearchAsync(["When to plant out broad beans?"]);

try
{
    // Production: leave WaitTimeout at its default of 20 minutes. Zero reads the search once, then throws if it is
    // still running.
    search = await client.WaitForSearchAsync(
        search.Id,
        new RequestOptions { WaitTimeout = TimeSpan.Zero }
    );
}
catch (SearchWaitTimeoutException e) when (e.SearchId is not null)
{
    Console.WriteLine($"Still running: {e.SearchId}");
    search = await client.WaitForSearchAsync(e.SearchId);
}
Console.WriteLine($"Search {search.Id}: {search.Status} (complete: {search.IsComplete})");
// snippet:end
