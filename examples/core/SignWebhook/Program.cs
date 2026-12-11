// snippet:start sign_webhook helper.signWebhookForTesting helper.sampleWebhookBody helper.verifyWebhook
using AlsoAsked;
using AlsoAsked.Testing;

var body = WebhookSigner.SampleBody;
var headers = WebhookSigner.SignWebhookForTesting(
    body.Span,
    "a-test-signing-key",
    DateTimeOffset.UtcNow
);

var webhookEvent = Webhooks.Verify(body.Span, headers, "a-test-signing-key");
Console.WriteLine($"Event {webhookEvent.EventId} for search {webhookEvent.Search.Id}");
// snippet:end
