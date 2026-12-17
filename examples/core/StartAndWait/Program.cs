// snippet:start start_and_wait op.startSearch helper.waitForSearch
using AlsoAsked;

var client = AlsoAskedClient.FromEnvironmentVariables();
var pending = await client.StartSearchAsync(["When to plant out broad beans?"]);
Console.WriteLine($"Started {pending.Id}");

var search = await client.WaitForSearchAsync(
    pending.Id,
    new RequestOptions { WaitTimeout = TimeSpan.FromMinutes(2) }
);
Console.WriteLine($"{search.Id}: {search.Status}");
// snippet:end
