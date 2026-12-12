// snippet:start retry_loop op.performSearch helper.newIdempotencyKey option.maxRetries
using AlsoAsked;

string[] terms = ["When to plant out broad beans?"];

// The loop below does the retrying, so the client's own retries are off.
var clientOptions = new AlsoAskedClientOptions { MaxRetries = 0 };
using var client = AlsoAskedClient.FromEnvironmentVariables(clientOptions);

// Created once, outside the loop: every attempt carries it, so a repeat is replayed, not charged again.
var options = new SearchOptions { IdempotencyKey = client.NewIdempotencyKey() };

Search? search = null;
for (var attempt = 1; search is null; attempt++)
{
    try
    {
        search = await client.PerformSearchAsync(terms, options);
    }
    catch (AlsoAskedException e)
        when (attempt < 3 && (e.Retryable || e is SearchOutcomeUnknownException))
    {
        Console.WriteLine(
            e is SearchOutcomeUnknownException
                ? $"Attempt {attempt} had an unknown outcome; resending with the same key"
                : $"Attempt {attempt} failed; retrying"
        );
        // Production: back off for seconds, not milliseconds.
        await Task.Delay(TimeSpan.FromMilliseconds(Math.Pow(2, attempt) * 10));
    }
}
Console.WriteLine($"Search {search.Id}: {search.Status}");
// snippet:end
