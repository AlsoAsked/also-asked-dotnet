// snippet:start get_account op.getAccount
using AlsoAsked;

using var client = AlsoAskedClient.FromEnvironmentVariables();
var account = await client.GetAccountAsync();

Console.WriteLine($"Plan: {account.PlanType}");
Console.WriteLine(
    $"Credits: {account.Credits} (plan {account.PlanCredits}, pay as you go {account.PayAsYouGoCredits})"
);
if (account.Meta.RateLimit is { } rateLimit)
{
    Console.WriteLine($"Rate limit: {rateLimit.Remaining} of {rateLimit.Limit} left");
}
// snippet:end
