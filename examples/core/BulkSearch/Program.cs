// snippet:start bulk_search op.startSearch helper.waitForSearch
using AlsoAsked;

var terms = Enumerable
    .Range(0, 1000)
    .Select(number => $"how to grow broad beans {number}")
    .ToList();
const int batchSize = 100;
var client = AlsoAskedClient.FromEnvironmentVariables();

for (var start = 0; start < terms.Count; start += batchSize)
{
    var number = start / batchSize;
    try
    {
        // NotifyWebhooks = false keeps webhook bodies of this size off your endpoint; poll instead.
        var started = await client.StartSearchAsync(
            terms.GetRange(start, batchSize),
            new SearchOptions { NotifyWebhooks = false }
        );
        var search = await client.WaitForSearchAsync(
            started.Id,
            new RequestOptions { WaitTimeout = TimeSpan.FromMinutes(5) }
        );
        Console.WriteLine($"Batch {number}: {search.Id} {search.Status}");
        if (search.Meta?.RateLimit is { } rateLimit)
        {
            Console.WriteLine($"  {rateLimit.Remaining} requests left");
            if (rateLimit.Remaining == 0)
            {
                // Pace the next batch to the window's reset.
                await Task.Delay(rateLimit.ResetAt - DateTimeOffset.UtcNow);
            }
        }
    }
    catch (RateLimitException e)
    {
        Console.WriteLine(
            $"Rate limited at batch {number}; retry after {e.RetryAfter?.TotalSeconds}"
        );
        break;
    }
}
// snippet:end
