# AlsoAsked .NET SDK

Package `AlsoAsked`, import `AlsoAsked`. The .NET client for the [AlsoAsked API](https://developers.alsoasked.com).

Status: pre-release; names may change before 1.0.0. Nothing has been published to NuGet yet, and every method of
this signature-only build throws `NotImplementedException`.

## Install

```sh
dotnet add package AlsoAsked
```

Runs on .NET 10, or on .NET Framework 4.7.2 and later through the netstandard2.0 build.

## Quick start

Create a sandbox key at <https://alsoasked.com/developer/keys> (any plan) and set `ALSOASKED_API_KEY`:

<!-- snippet: quickstart -->
```csharp
using AlsoAsked;

using var client = AlsoAskedClient.FromEnvironmentVariables();
var search = await client.PerformSearchAsync(["how to make cold brew"]);
foreach (var query in search.Queries)
{
    Console.WriteLine(query.IsSuccess ? query.Term : $"{query.Term}: {query.Status}");
    foreach (var result in query.ResultsDepthFirst())
    {
        Console.WriteLine($"{new string(' ', 2 * result.Position.Count)}{result.Question}");
    }
}
Console.WriteLine($"Credits left: {search.Meta?.Credits}");
```

`PerformSearchAsync` waits until the search is complete, typically 15 to 30 seconds and at most 20 minutes. A search
can succeed with some queries in the `error` status, so check `IsSuccess` per query.

## Configuration

Pass an `AlsoAskedClientOptions` with init-only properties: `Environment` (an assertion that the key is live or
sandbox), `BaseUrl` (a `System.Uri`), `RequestTimeout`, `MaxRetries`, `MaxRetryWait`, `HttpClient` and
`UserAgentSuffix`. Durations are `TimeSpan` values. Live or sandbox is inferred from the key prefix. Create one client
and share it; for dependency injection, register it as a singleton:

```csharp
builder.Services.AddSingleton(_ => AlsoAskedClient.FromEnvironmentVariables());
```

`FromEnvironmentVariables()` also reads `ALSOASKED_BASE_URL` when it is set.

## Errors

Every exception extends `AlsoAskedException`; responses from the API extend `ApiException`. Three names clash with
.NET types (`AuthenticationException`, `ValidationException` and `ConfigurationException`), so catch those through
the namespace:

<!-- snippet: handle_errors -->
```csharp
using AlsoAsked;

using var client = AlsoAskedClient.FromEnvironmentVariables();
try
{
    var search = await client.PerformSearchAsync(["how to make cold brew"]);
    Console.WriteLine($"{search.Id}: {search.Status}");
}
catch (SearchOutcomeUnknownException e)
{
    // The search may exist and be charged: resend with the same terms, options and key.
    Report("outcome unknown", e);
    Console.WriteLine($"Resend with IdempotencyKey {e.IdempotencyKey} before {e.RetryBefore:u}");
}
catch (SearchWaitTimeoutException e)
{
    // Still running: wait again with WaitForSearchAsync; don't perform it again.
    Report($"still running: {e.SearchId}", e);
}
catch (SearchDeletedException e)
{
    Report("deleted while waiting", e);
}
catch (AlsoAsked.ValidationException e)
{
    Report("validation", e);
    foreach (var fieldError in e.FieldErrors)
        Console.WriteLine($"  {fieldError.Field}: {fieldError.Message}");
}
catch (IdempotencyKeyMismatchException e)
{
    Report("key already used for another search", e);
}
catch (RateLimitException e)
{
    Report($"rate limited, retry after {e.RetryAfter}", e);
}
catch (AlsoAsked.AuthenticationException e)
{
    Report("check ALSOASKED_API_KEY", e);
}
catch (InsufficientPlanException e)
{
    Report("plan has no API access", e);
}
catch (InsufficientCreditsException e)
{
    Report("not enough credits", e);
}
catch (BadRequestException e)
{
    Report("bad request", e);
}
catch (NotFoundException e)
{
    Report("not in the search history", e);
}
catch (UnknownEndpointException e)
{
    Report("check the base URL includes /v1.1", e);
}
catch (MethodNotAllowedException e)
{
    Report($"method not allowed; allowed: {e.Allow}", e);
}
catch (ServerException e)
{
    Report("server error", e);
}
catch (ApiException e)
{
    Report($"HTTP {e.StatusCode} {e.ErrorType}", e);
}
catch (UnexpectedResponseException e)
{
    Report($"unexpected HTTP {e.StatusCode} {e.Location}", e);
}
catch (ApiTimeoutException e)
{
    Report("timed out", e);
}
catch (ApiConnectionException e)
{
    Report("no response", e);
}
catch (InvalidArgumentException e)
{
    Report($"invalid {e.Argument}", e);
}
catch (AlsoAsked.ConfigurationException e)
{
    Report("configuration", e);
}
catch (WebhookVerificationException e)
{
    Report($"webhook not verified: {e.Reason}", e);
}
catch (WebhookMalformedBodyException e)
{
    Report("webhook body unusable", e);
}
catch (WebhookBodyTooLargeException e)
{
    Report($"webhook body over {e.MaxBodyBytes} bytes", e);
}
catch (AlsoAskedException e)
{
    // A type added by a later SDK version.
    Report("other", e);
}

static void Report(string what, AlsoAskedException e) =>
    Console.WriteLine(
        $"{what}: {e.Message} (request {e.RequestId}, ray {e.RayId}, retryable {e.Retryable})"
    );
```

`Retryable` says whether sending the exact call again is safe. It is false on `SearchOutcomeUnknownException`: calling
`PerformSearchAsync` again generates a new key and can create and charge a second search. Resend with the same terms
in the same order, the same options and `IdempotencyKey` set to the exception's key, before its `RetryBefore`.

## Retrying yourself

Create the idempotency key outside your retry loop with `client.NewIdempotencyKey()`, and pass it in
`SearchOptions.IdempotencyKey` on every attempt, with the same terms in the same order.

## Queue jobs

Store the key with the job, and pass it on every run of the job, so a redelivery returns the search it already
created.

## Webhooks

The handler for ASP.NET Core minimal APIs reads the body with `Webhooks.VerifyAsync`, because ASP.NET Core forbids
synchronous body reads, and raises Kestrel's 30,000,000-byte body limit for its endpoint:

<!-- snippet: webhook_aspnetcore -->
```csharp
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

// Kestrel stops reading a body at 30,000,000 bytes; [RequestSizeLimit] raises it for this endpoint only.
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
```

| Framework | Handler | Body limit |
|---|---|---|
| ASP.NET Core minimal APIs | [`examples/webhooks/aspnetcore-minimal-api`](examples/webhooks/aspnetcore-minimal-api/Program.cs) | Kestrel's 30,000,000 bytes, raised per endpoint with `[RequestSizeLimit]` |

AlsoAsked waits 30 seconds in total for each delivery, so verify, queue the search ID and answer within that time.
Answer with an empty or tiny body: a response body over 1 MiB fails the attempt. Redirects aren't followed, and there
are up to 10 attempts over about 45 minutes, each with a new timestamp and signature and the same `EventId`, so
deduplicate on `EventId`. The endpoint needs a certificate from a public CA.

## Rate limits

The API allows 200 requests per rolling 5 minutes per API key and per IP address. The client waits out a 429's
`Retry-After` up to `MaxRetryWait` (60 seconds by default), and every response's `Meta.RateLimit` lets you pace
yourself.

## Large bodies

A 1,000-term search is about 67 MB at depth 2 and about 250 MB at depth 3. `Webhooks.VerifyAsync` reads at most 1 GiB
unless you pass another `maxBodyBytes`. A request body over 8 MB gets an HTML 413, raised as `ApiException`.

## Blocking times

Under the defaults, `GetAccountAsync` blocks for at most about 2.5 minutes to the last response headers,
`StartSearchAsync` for about 2.5 minutes plus up to 15 seconds of 409 retries, and `PerformSearchAsync` and
`WaitForSearchAsync` for at most 20 minutes. Reading a large body adds time; a
`CancellationToken` is the only total bound.

## Network

SDK-owned clients share one `HttpClient` that never follows redirects. An injected `HttpClient` keeps its own
redirect setting, and its `Timeout` caps each attempt, so build it with `AllowAutoRedirect = false` and
`Timeout = Timeout.InfiniteTimeSpan`. Apps that load the netstandard2.0 build (.NET Framework, and .NET 8 or 9) get
the runtime's own connection and DNS defaults. .NET Framework apps may need binding redirects for `System.Memory`,
`System.Runtime.CompilerServices.Unsafe` and `System.Text.Json`, and an ASP.NET app needs
`<httpRuntime targetFramework="4.7.2">` or later in web.config. Language and region codes are case-sensitive and are
the API's own codes (`iw`, not `he`, for Hebrew), so use the `Language` and `Region` constants.

## Verifying a release

Releases will carry a build attestation that `gh attestation verify` checks; the command is added with the first
release.

## Support policy

Version 1.x targets API v1.1. Only the latest major version gets fixes. Report security problems as
[SECURITY.md](SECURITY.md) describes.

## Links

- [API reference](https://developers.alsoasked.com) and its [`llms.txt`](https://developers.alsoasked.com/llms.txt)
- [Examples](examples/README.md)
- [Changelog](CHANGELOG.md)
