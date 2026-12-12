// snippet:start timeouts_and_cancellation op.performSearch option.requestTimeout option.maxRetries helper.newIdempotencyKey
using AlsoAsked;

string[] terms = ["When to plant out broad beans?"];
using var client = AlsoAskedClient.FromEnvironmentVariables();

// Created before the call, so it survives a timeout or a cancel.
var options = new SearchOptions { IdempotencyKey = client.NewIdempotencyKey() };

var impatientOptions = new AlsoAskedClientOptions
{
    // Production: leave RequestTimeout and MaxRetries at their defaults; these exercise the timeout path here.
    MaxRetries = 0,
    RequestTimeout = TimeSpan.FromMilliseconds(1),
};
using var impatient = AlsoAskedClient.FromEnvironmentVariables(impatientOptions);
try
{
    await impatient.GetAccountAsync();
}
catch (ApiTimeoutException e)
{
    Console.WriteLine($"Timed out after {e.Attempts} attempt");
}
try
{
    await impatient.PerformSearchAsync(terms, options);
}
catch (SearchOutcomeUnknownException e)
{
    Console.WriteLine(
        $"Outcome unknown; the error carries the key: {e.IdempotencyKey == options.IdempotencyKey}"
    );
}

// A token cancels a call and bounds it, retries included. It doesn't stop or refund a search; the key still
// identifies it.
using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(2));
var search = await client.PerformSearchAsync(terms, options, cancellationToken: deadline.Token);
Console.WriteLine($"Search {search.Id}: {search.Status}");
// snippet:end
