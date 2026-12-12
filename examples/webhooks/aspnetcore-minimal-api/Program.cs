// snippet:start webhook_aspnetcore helper.verifyWebhook.request
using System.Collections.Concurrent;
using System.Threading.Channels;
using AlsoAsked;
using Microsoft.AspNetCore.Mvc;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddSingleton(_ => AlsoAskedClient.FromEnvironmentVariables());
builder.Services.AddSingleton(Channel.CreateUnbounded<string>());
builder.Services.AddSingleton<SearchesThisAppMade>();
var signingKey = builder.Configuration["ALSOASKED_WEBHOOK_SIGNING_KEY"]
    ?? throw new InvalidOperationException("Set ALSOASKED_WEBHOOK_SIGNING_KEY.");
var app = builder.Build();

// Deliveries reach 250 MB: raise Kestrel's 30,000,000-byte limit here and keep VerifyAsync's 1 GiB cap, or valid events get a 413.
app.MapPost(
    "/webhooks/alsoasked",
    [RequestSizeLimit(1_073_741_824)]
    async (
        HttpContext context,
        AlsoAskedClient client,
        Channel<string> searchIds,
        SearchesThisAppMade searches,
        ILogger<Program> logger
    ) =>
    {
        try
        {
            var webhookEvent = await Webhooks.VerifyAsync(
                context.Request.Body,
                context.Request.Headers,
                signingKey,
                cancellationToken: context.RequestAborted
            );

            // One key signs live and sandbox events: ignore the other environment's. A v1 body has
            // no environment; accept it only for a search this app made.
            var ours = webhookEvent.Environment is null
                ? searches.Contains(webhookEvent.Search.Id)
                : webhookEvent.Environment == client.Environment;
            if (!ours)
                return Results.NoContent();

            // Queue the search ID, never the raw request, and answer within 30 seconds.
            await searchIds.Writer.WriteAsync(webhookEvent.Search.Id, context.RequestAborted);
            logger.LogInformation("Queued search {SearchId}", webhookEvent.Search.Id);
            return Results.NoContent();
        }
        catch (WebhookVerificationException e)
        {
            logger.LogWarning("Webhook not verified: {Reason}", e.Reason);
            return Results.Unauthorized();
        }
        catch (WebhookMalformedBodyException e)
        {
            // A retry rebuilds the same body, so answer 2xx.
            logger.LogError(e, "Webhook body unusable");
            return Results.NoContent();
        }
        catch (WebhookBodyTooLargeException e)
        {
            logger.LogError(e, "Webhook body over {MaxBodyBytes} bytes", e.MaxBodyBytes);
            return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
        }
    }
);

app.Run();

// Stands in for the app's own record of the searches it started.
internal sealed class SearchesThisAppMade
{
    private readonly ConcurrentDictionary<string, bool> _ids = new(StringComparer.Ordinal);

    public void Add(string searchId) => _ids[searchId] = true;

    public bool Contains(string searchId) => _ids.ContainsKey(searchId);
}
// snippet:end
