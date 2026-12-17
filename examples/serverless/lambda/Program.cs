// snippet:start serverless op.startSearch option.maxRetryWait
using AlsoAsked;

// The platform calls the handler with an event and a token that is cancelled when it ends the invocation.
var handler = new SearchHandler();
var response = await handler.HandleAsync(
    new SearchEvent("job-1", ["When to plant out broad beans?"]),
    CancellationToken.None
);
Console.WriteLine($"{response.StatusCode} {response.Body}");

internal sealed record SearchEvent(string Id, IReadOnlyList<string> Terms);

internal sealed record SearchResponse(int StatusCode, string Body);

internal sealed class SearchHandler
{
    // Lambda creates one handler per execution environment, so every invocation reuses this client.
    private readonly AlsoAskedClient _client = AlsoAskedClient.FromEnvironmentVariables(
        // Zero makes a 429 throw at once instead of sleeping through the invocation, so the platform's retry paces it.
        new AlsoAskedClientOptions { MaxRetryWait = TimeSpan.Zero }
    );

    public async Task<SearchResponse> HandleAsync(
        SearchEvent input,
        CancellationToken cancellationToken
    )
    {
        // A deadline on each call, inside the invocation's own: leave time to answer. Production: set it from the
        // time the platform says is left.
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(20));
        try
        {
            // Start the search and return; the result arrives at your webhook endpoint, not in this invocation.
            // The event's own ID is the key, so a retried invocation resends the same search.
            var search = await _client.StartSearchAsync(
                input.Terms,
                new SearchOptions { NotifyWebhooks = true, IdempotencyKey = input.Id },
                cancellationToken: deadline.Token
            );
            return new SearchResponse(202, search.Id);
        }
        catch (OperationCanceledException)
        {
            return new SearchResponse(504, "Out of time; the platform retries with the same key");
        }
        catch (AlsoAskedException e)
        {
            return new SearchResponse(e.Retryable ? 503 : 500, e.Message);
        }
    }
}
// snippet:end
