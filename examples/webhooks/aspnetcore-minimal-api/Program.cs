// snippet:start webhook_aspnetcore helper.verifyWebhook.request
using System.Threading.Channels;
using AlsoAsked;
using Microsoft.AspNetCore.Mvc;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddSingleton(_ => AlsoAskedClient.FromEnvironmentVariables());
builder.Services.AddSingleton(Channel.CreateUnbounded<string>());
var signingKey = builder.Configuration["ALSOASKED_WEBHOOK_SIGNING_KEY"]
    ?? throw new InvalidOperationException("Set ALSOASKED_WEBHOOK_SIGNING_KEY.");
var app = builder.Build();

// Deliveries reach 250 MB: raise Kestrel's 30,000,000-byte limit here, and pass maxBodyBytes too to accept more than the 32 MiB default.
app.MapPost(
    "/webhooks/alsoasked",
    [RequestSizeLimit(33_554_432)]
    async (
        HttpContext context,
        AlsoAskedClient client,
        Channel<string> searchIds,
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

            // One key signs live and sandbox events: ignore the other environment's.
            var ours = webhookEvent.Environment == client.Environment;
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
// snippet:end
