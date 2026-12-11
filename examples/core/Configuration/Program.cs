// snippet:start configuration ctor.fromEnv op.getAccount
using AlsoAsked;

using var client = AlsoAskedClient.FromEnvironmentVariables(
    new AlsoAskedClientOptions { Environment = ApiEnvironment.Sandbox, MaxRetries = 0 }
);
var account = await client.GetAccountAsync();
Console.WriteLine($"Credits: {account.Credits}");
// snippet:end
