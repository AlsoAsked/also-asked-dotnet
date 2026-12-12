// snippet:start get_search op.getSearch helper.Search.isComplete helper.Search.isDeleted helper.Search.resultsDepthFirst helper.Result.resultsDepthFirst
using AlsoAsked;

using var client = AlsoAskedClient.FromEnvironmentVariables();
var search = await client.GetSearchAsync("9J1VrsN0ku2E6xW8M5Xh3zylpfZgIcba");

if (search.IsDeleted)
{
    Console.WriteLine("The search was deleted");
}
if (!search.IsComplete)
{
    Console.WriteLine($"Still {search.Status}; wait for it with WaitForSearchAsync");
}
foreach (var result in search.ResultsDepthFirst())
{
    // result.ResultsDepthFirst() yields only that question's descendants.
    Console.WriteLine(result.Question);
}
// snippet:end
