// snippet:start configuration ctor.fromEnv op.getAccount
using AlsoAsked;

using var client = AlsoAskedClient.FromEnvironmentVariables(
    // Production: leave MaxRetries at its default; 0 turns the client's retries off, so CI sees errors at once.
    new AlsoAskedClientOptions { Environment = ApiEnvironment.Sandbox, MaxRetries = 0 }
);
var account = await client.GetAccountAsync();
Console.WriteLine($"Credits: {account.Credits}");
// snippet:end
