// snippet:start idempotency_key helper.newIdempotencyKey
using AlsoAsked;

using var client = AlsoAskedClient.FromEnvironmentVariables();
string[] terms = ["When to plant out broad beans?"];

// Once, when you create the job. Store it with the job.
var key = client.NewIdempotencyKey();

// Each time the job runs. A repeat returns the search the key created and doesn't charge again.
var search = await client.PerformSearchAsync(terms, new SearchOptions { IdempotencyKey = key });
Console.WriteLine($"Search {search.Id}: {search.Status}");
// snippet:end
