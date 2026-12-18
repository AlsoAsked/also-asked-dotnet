// snippet:start bulk_search op.startSearch helper.waitForSearch
using AlsoAsked;

var terms = Enumerable
    .Range(0, 1000)
    .Select(number => $"how to grow broad beans {number}")
    .ToList();
const int batchSize = 100;
var client = AlsoAskedClient.FromEnvironmentVariables();
var stillRunning = new List<string>();

for (var start = 0; start < terms.Count; start += batchSize)
{
    var number = start / batchSize;
    Search started;
    try
    {
        started = await StartBatchAsync(client, terms.GetRange(start, batchSize));
    }
    catch (RateLimitException e)
    {
        Console.WriteLine(
            $"Rate limited at batch {number}; start again from it after {e.RetryAfter?.TotalSeconds} seconds"
        );
        break;
    }

    Search search;
    try
    {
        search = await client.WaitForSearchAsync(started.Id);
    }
    catch (SearchWaitTimeoutException)
    {
        // The batch is still running: keep its ID, and get it later with GetSearchAsync.
        stillRunning.Add(started.Id);
        continue;
    }
    Console.WriteLine($"Batch {number}: {search.Id} {search.Status}");
    if (search.Meta?.RateLimit is { } rateLimit)
    {
        Console.WriteLine($"  {rateLimit.Remaining} requests left");
        if (rateLimit.Remaining == 0)
        {
            // Pace the next batch to the window's reset, which may already have passed.
            var untilReset = rateLimit.ResetAt - DateTimeOffset.UtcNow;
            await Task.Delay(untilReset > TimeSpan.Zero ? untilReset : TimeSpan.Zero);
        }
    }
}
if (stillRunning.Count > 0)
{
    Console.WriteLine($"Still running: {string.Join(", ", stillRunning)}");
}

// Start one batch; after an unknown outcome, send it once more with the same key, so it can't start twice.
static async Task<Search> StartBatchAsync(AlsoAskedClient client, List<string> batch)
{
    try
    {
        // NotifyWebhooks = false keeps webhook bodies of this size off your endpoint; poll instead.
        return await client.StartSearchAsync(batch, new SearchOptions { NotifyWebhooks = false });
    }
    catch (SearchOutcomeUnknownException e)
    {
        // The options the error carries are a copy without the key, so set it on that copy.
        var options = e.SearchInputs.Options;
        options.IdempotencyKey = e.IdempotencyKey;
        return await client.StartSearchAsync(e.SearchInputs.Terms, options);
    }
}
// snippet:end
