// snippet:start safe_resend op.performSearch option.maxRetries
using AlsoAsked;

string[] terms = ["When to plant out broad beans?"];

// Production: leave MaxRetries at its default; 0 shows the unknown outcome at once.
var clientOptions = new AlsoAskedClientOptions { MaxRetries = 0 };
using var client = AlsoAskedClient.FromEnvironmentVariables(clientOptions);

Search search;
try
{
    search = await client.PerformSearchAsync(terms);
}
catch (SearchOutcomeUnknownException e)
{
    Console.WriteLine("Outcome unknown; resending with the same key");
    // Same terms in the same order, the same options and the error's key, before e.RetryBefore. The options the
    // error carries are a copy without the key, so set it on that copy.
    var options = e.SearchInputs.Options;
    options.IdempotencyKey = e.IdempotencyKey;
    search = await client.PerformSearchAsync(e.SearchInputs.Terms, options);
}
Console.WriteLine($"Search {search.Id}: {search.Status}");
// snippet:end
