// snippet:start search_options op.performSearch
using AlsoAsked;

using var client = AlsoAskedClient.FromEnvironmentVariables();
var search = await client.PerformSearchAsync(
    ["When to plant out broad beans?", "How to grow broad beans?"],
    new SearchOptions
    {
        Language = Language.En,
        Region = Region.Gb,
        Depth = 3,
    }
);
Console.WriteLine($"Search {search.Id}: {search.Status}");
// snippet:end
