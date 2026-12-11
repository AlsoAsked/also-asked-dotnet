// snippet:start catch_errors op.performSearch
using AlsoAsked;

using var client = AlsoAskedClient.FromEnvironmentVariables();
try
{
    var search = await client.PerformSearchAsync(["how to make cold brew"]);
    Console.WriteLine($"Search {search.Id} is complete");
}
catch (InsufficientCreditsException)
{
    Console.WriteLine("Out of credits");
}
catch (RateLimitException e)
{
    Console.WriteLine($"Rate limited; retry after {e.RetryAfter?.TotalSeconds} seconds");
}
catch (AlsoAsked.ValidationException e)
{
    foreach (var fieldError in e.FieldErrors)
    {
        Console.WriteLine($"{fieldError.Field}: {fieldError.Message}");
    }
}
catch (AlsoAskedException e)
{
    Console.WriteLine($"{e.Message} (request ID {e.RequestId ?? "none"})");
}
// snippet:end
