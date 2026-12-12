// snippet:start delete_search op.deleteSearch
using AlsoAsked;

using var client = AlsoAskedClient.FromEnvironmentVariables();
var meta = await client.DeleteSearchAsync("9J1VrsN0ku2E6xW8M5Xh3zylpfZgIcba");
Console.WriteLine($"Deleted; request ID {meta.RequestId ?? "none"}");
// snippet:end
