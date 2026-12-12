// snippet:start rate_limits op.getAccount option.maxRetryWait
using AlsoAsked;

// MaxRetryWait is the longest 429 Retry-After the client sleeps through; zero turns the wait off.
using var client = AlsoAskedClient.FromEnvironmentVariables(
    new AlsoAskedClientOptions { MaxRetryWait = TimeSpan.FromSeconds(60) }
);

try
{
    var account = await client.GetAccountAsync();
    if (account.Meta.RateLimit is { } rateLimit)
    {
        Console.WriteLine($"{rateLimit.Remaining} of {rateLimit.Limit} requests left");
    }
    Console.WriteLine($"Credits: {account.Credits}");
}
catch (RateLimitException e)
{
    // Longer than MaxRetryWait: wait it out yourself, or pace the next call from Meta.RateLimit.
    Console.WriteLine($"Rate limited; retry after {e.RetryAfter?.TotalSeconds} seconds");
    throw;
}
// snippet:end
