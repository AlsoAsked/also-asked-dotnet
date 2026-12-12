// snippet:start perform_search op.performSearch ctor.SearchOptions ctor.Coordinates helper.newIdempotencyKey helper.Query.isSuccess helper.Query.resultsDepthFirst
using AlsoAsked;

using var client = AlsoAskedClient.FromEnvironmentVariables();
var search = await client.PerformSearchAsync(
    ["When to plant out broad beans?", "How to grow broad beans?", "When to harvest broad beans?"],
    new SearchOptions
    {
        Language = Language.En,
        Region = Region.Gb,
        Depth = 3,
        Fresh = false,
        NotifyWebhooks = true,
        Coordinates = new Coordinates(51.5072, -0.1276),
        IdempotencyKey = client.NewIdempotencyKey(),
    }
);

foreach (var query in search.Queries)
{
    Console.WriteLine($"{query.Term}: {query.Status}");
    if (query.IsSuccess)
    {
        foreach (var result in query.ResultsDepthFirst())
        {
            Console.WriteLine($"  {result.Question}");
        }
    }
}
// snippet:end
