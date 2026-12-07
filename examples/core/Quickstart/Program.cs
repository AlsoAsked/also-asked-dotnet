// snippet:start quickstart ctor.fromEnv op.performSearch helper.Query.isSuccess helper.Query.resultsDepthFirst
using AlsoAsked;

using var client = AlsoAskedClient.FromEnvironmentVariables();
var search = await client.PerformSearchAsync(["how to make cold brew"]);
foreach (var query in search.Queries)
{
    Console.WriteLine(query.IsSuccess ? query.Term : $"{query.Term}: {query.Status}");
    foreach (var result in query.ResultsDepthFirst())
    {
        Console.WriteLine($"{new string(' ', 2 * result.Position.Count)}{result.Question}");
    }
}
Console.WriteLine($"Credits left: {search.Meta?.Credits}");
// snippet:end
