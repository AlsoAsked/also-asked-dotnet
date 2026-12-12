// snippet:start verify_webhook helper.verifyWebhook helper.sampleWebhookBody helper.signWebhookForTesting
using AlsoAsked;
using AlsoAsked.Testing;

var signingKey = Environment.GetEnvironmentVariable("ALSOASKED_WEBHOOK_SIGNING_KEY") ?? "";

// Returns the HTTP status to answer a delivery with.
int Handle(
    ReadOnlyMemory<byte> rawBody,
    IReadOnlyDictionary<string, IReadOnlyList<string>> headers,
    string appEnvironment
)
{
    try
    {
        var webhookEvent = Webhooks.Verify(rawBody.Span, headers, signingKey);
        if (webhookEvent.Environment != appEnvironment)
        {
            Console.WriteLine(
                $"Ignored an event from {webhookEvent.Environment ?? "an unknown environment"}"
            );
            return 200;
        }
        Console.WriteLine($"Event {webhookEvent.EventId} for search {webhookEvent.Search.Id}");
        return 200;
    }
    catch (WebhookVerificationException e)
    {
        Console.WriteLine($"Rejected: {e.Reason}");
        return 401;
    }
    catch (WebhookMalformedBodyException)
    {
        Console.WriteLine("Malformed body; log it and answer 2xx so it is not redelivered");
        return 200;
    }
}

var body = WebhookSigner.SampleBody;
var signed = WebhookSigner.SignWebhookForTesting(body.Span, signingKey, DateTimeOffset.UtcNow);

// A delivery without the signature headers is rejected.
Handle(
    body,
    new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase)
    {
        ["content-type"] = ["application/json"],
    },
    ApiEnvironment.Live
);

// A signed delivery from another environment is acknowledged and ignored.
Handle(body, signed, ApiEnvironment.Sandbox);

// A signed delivery from this app's environment is accepted.
Handle(body, signed, ApiEnvironment.Live);
// snippet:end
