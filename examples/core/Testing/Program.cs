// snippet:start testing option.httpClient helper.verifyWebhook helper.sampleWebhookBody helper.signWebhookForTesting
using System.Net;
using System.Text;
using AlsoAsked;
using AlsoAsked.Testing;

const string signingKey = "a-test-signing-key";

// Your own code under test: it takes the client, so a test can pass one built on a fake HttpMessageHandler.
static async Task<string> DescribeCreditsAsync(AlsoAskedClient client) =>
    $"Credits: {(await client.GetAccountAsync()).Credits}";

// Your own webhook handler under test: it answers a status and queues the search ID of an event for its environment.
static int HandleWebhook(
    ReadOnlyMemory<byte> body,
    IReadOnlyDictionary<string, IReadOnlyList<string>> headers,
    string appEnvironment,
    List<string> queue
)
{
    try
    {
        var webhookEvent = Webhooks.Verify(body.Span, headers, signingKey);
        if (webhookEvent.Environment == appEnvironment)
        {
            queue.Add(webhookEvent.Search.Id);
        }
        return 204;
    }
    catch (WebhookVerificationException)
    {
        return 401;
    }
}

// A fake transport that answers the account call without a network.
const string accountJson = """
    {"id":"6G8QgoK9ar0E1pB7Rl0LN5mxljdAvBWb","name":"Example","email":"example@example.com","plan_type":"pro",
     "credits":110,"web_credits":100,"api_credits":10,
     "credits_reset_at":"2023-02-01T00:00:00+00:00","registered_at":"2023-01-01T00:00:00+00:00"}
    """;
using var handler = new FakeHandler(accountJson);
using var http = new HttpClient(handler);
using var client = new AlsoAskedClient(
    "aa-sandbox-0000000000000000",
    new AlsoAskedClientOptions { HttpClient = http }
);
Console.WriteLine(await DescribeCreditsAsync(client));

// The sample body is a live event; sign it as AlsoAsked does, then send it each way a handler must cope with.
var body = WebhookSigner.SampleBody;
var now = DateTimeOffset.UtcNow;
var valid = WebhookSigner.SignWebhookForTesting(body.Span, signingKey, now);
var stale = WebhookSigner.SignWebhookForTesting(body.Span, signingKey, now.AddSeconds(-301));
var tampered = Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(body.Span) + " ");

var queue = new List<string>();
Console.WriteLine(
    $"valid: {HandleWebhook(body, valid, ApiEnvironment.Live, queue)}, queued {queue.Count}"
);
Console.WriteLine(
    $"tampered: {HandleWebhook(tampered, valid, ApiEnvironment.Live, queue)}, queued {queue.Count}"
);
Console.WriteLine(
    $"stale: {HandleWebhook(body, stale, ApiEnvironment.Live, queue)}, queued {queue.Count}"
);
Console.WriteLine(
    $"other environment: {HandleWebhook(body, valid, ApiEnvironment.Sandbox, queue)}, queued {queue.Count}"
);

internal sealed class FakeHandler(string json) : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken
    ) =>
        Task.FromResult(
            new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json"),
            }
        );
}
// snippet:end
