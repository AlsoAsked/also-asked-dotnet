// snippet:start quickstart ctor.fromEnv op.performSearch helper.Query.isSuccess helper.Query.resultsDepthFirst
using AlsoAsked;

using var client = AlsoAskedClient.FromEnvironmentVariables();
var search = await client.PerformSearchAsync(
    ["how to brew coffee"],
    new SearchOptions { Language = "en", Region = "gb" }
);
foreach (var query in search.Queries)
{
    Console.WriteLine(query.Term);
    if (!query.IsSuccess)
    {
        Console.WriteLine($"  status: {query.Status}");
    }
    foreach (var result in query.ResultsDepthFirst())
    {
        Console.WriteLine($"  {result.Question}");
    }
}
Console.WriteLine($"Credits left: {search.Meta?.Credits}");
// snippet:end
