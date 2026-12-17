# AlsoAsked .NET SDK

The official .NET client for the [AlsoAsked API](https://developers.alsoasked.com). Give it a list of terms and get back
the People Also Ask questions for each one, as a tree of typed objects.

## Install

```sh
dotnet add package AlsoAsked
```

Requires .NET 10, or .NET Framework 4.7.2 or later through the `netstandard2.0` build. On .NET 10 the package depends
only on `Microsoft.Extensions.Logging.Abstractions`.

## Quick start

Create an API key at <https://alsoasked.com/developer/keys> and set it as `ALSOASKED_API_KEY`. Start with a sandbox
key (`aa-sandbox-...`): any account can create one, and the sandbox API returns test results and uses separate sandbox
credits. A live key (`aa-live-...`) calls the live API, which needs a Pro plan.

<!-- snippet: quickstart -->
```csharp
using AlsoAsked;

var client = AlsoAskedClient.FromEnvironmentVariables();
var search = await client.PerformSearchAsync(
    ["how to brew coffee"],
    new SearchOptions { Language = "en", Region = "gb" }
);
foreach (var query in search.Queries)
{
    Console.WriteLine(query.Term);
    if (!query.IsSuccess)
    {
        Console.WriteLine($"  status: {query.Status}");
    }
    foreach (var result in query.ResultsDepthFirst())
    {
        Console.WriteLine($"  {result.Question}");
    }
}
Console.WriteLine($"Credits left: {search.Meta?.Credits}");
```

Three things to know before you build on this:

- **`PerformSearchAsync` waits for the results**, typically 15 to 30 seconds. In a web request, use `StartSearchAsync`
  and a [webhook](#webhooks) instead.
- **Every term has its own status.** A search with the status `success` can still hold a term with `no_results` or
  `error`, so check `query.IsSuccess`.
- **Results are a tree.** Each question has the questions that appeared under it in `Results`.
  `ResultsDepthFirst()` on a search, query or result walks the whole tree in one loop.

## What the client does

| Call | What it does |
|---|---|
| `PerformSearchAsync(terms, options)` | Perform a search and wait until it is complete. Costs credits. |
| `StartSearchAsync(terms, options)` | Start a search and return at once. Costs credits. |
| `WaitForSearchAsync(searchId)` | Wait for a search you started, polling until it is complete. |
| `GetSearchAsync(searchId)` | Get a search and its results, in whatever state it is. |
| `ListSearchesAsync(page, count)` | Get one page of the search history, newest first. |
| `IterateSearchesAsync()` | Loop over the whole search history with `await foreach`. |
| `DeleteSearchAsync(searchId)` | Delete a search from the search history. |
| `GetAccountAsync()` | Get the account, its plan and the credits left. |
| `Webhooks.Verify(rawBody, headers, signingKey)` | Check a webhook request is from AlsoAsked and read its event. `Webhooks.VerifyAsync` takes the body as a stream. |

Every method and property has an XML doc comment, so your editor (or your coding assistant) shows the details where you
need them.

## Search options

<!-- snippet: search_options -->
```csharp
using AlsoAsked;

var client = AlsoAskedClient.FromEnvironmentVariables();
var search = await client.PerformSearchAsync(
    ["When to plant out broad beans?", "How to grow broad beans?"],
    new SearchOptions
    {
        Language = Language.En,
        Region = Region.Gb,
        Depth = 3,
    }
);
Console.WriteLine($"Search {search.Id}: {search.Status}");
```

| Option | API default | What it does |
|---|---|---|
| `Language`, `Region` | `en`, `us` | Use the `Language` and `Region` constants: the codes are the API's own and case-sensitive. |
| `Depth` | 2 | Levels of child questions, 1 to 3. |
| `Fresh` | `false` | Fetch new results even when the API has stored results for a term. |
| `Coordinates` | none | A `new Coordinates(latitude, longitude)` to search from. |
| `NotifyWebhooks` | `true` | Send webhook events for this search. |
| `IdempotencyKey` | generated | See [Retrying without paying twice](#retrying-without-paying-twice). |

A term costs one credit at depth 1 or 2 and four at depth 3. Terms the API already has stored results for are free,
unless you set `Fresh = true`.

## Start now, collect later

`StartSearchAsync` returns as soon as the search exists. Collect the results from a webhook, or wait for them yourself:

<!-- snippet: start_and_wait -->
```csharp
using AlsoAsked;

var client = AlsoAskedClient.FromEnvironmentVariables();
var pending = await client.StartSearchAsync(["When to plant out broad beans?"]);
Console.WriteLine($"Started {pending.Id}");

var search = await client.WaitForSearchAsync(
    pending.Id,
    new RequestOptions { WaitTimeout = TimeSpan.FromMinutes(2) }
);
Console.WriteLine($"{search.Id}: {search.Status}");
```

## Webhooks

`Webhooks.VerifyAsync` reads the request body, verifies the signature and the timestamp, then returns the event with its
search. In an ASP.NET Core minimal API:

<!-- snippet: webhook_aspnetcore -->
```csharp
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
```

- Pass the raw body (here the request's `Body` stream), verify inside the request handler, answer with a 2xx within 30
  seconds, and do the work in a background service. The code answers 401 for a verification failure, 2xx for a
  malformed body and 413 for a body over the cap.
- One signing key signs live and sandbox events, so the handler ignores the events of the other environment.
- Events can arrive when a search is created, when it starts and when it finishes, and one can be delivered more than
  once. Deduplicate on `webhookEvent.EventId`, and let the background service check `IsComplete` on the search it
  fetches.
- A delivery can be hundreds of megabytes: a 1,000-term depth-3 search is about 250 MB. Kestrel's default body limit of
  30,000,000 bytes answers a body over it with a 413 before the SDK reads it, so the handler raises it for the
  endpoint with `[RequestSizeLimit]`. `VerifyAsync` reads at most 32 MiB (33,554,432 bytes) by default; to accept
  larger deliveries, raise `maxBodyBytes` too. Or set `NotifyWebhooks = false` for large searches and collect them
  with `GetSearchAsync`.

The handler is a complete program in
[the examples](https://github.com/AlsoAsked/also-asked-dotnet/tree/main/examples/webhooks/aspnetcore-minimal-api).

## Errors

Everything the SDK throws extends `AlsoAskedException`. Catch the cases you handle differently, then the base class:

<!-- snippet: catch_errors -->
```csharp
using AlsoAsked;

var client = AlsoAskedClient.FromEnvironmentVariables();
try
{
    var search = await client.PerformSearchAsync(["how to make cold brew"]);
    Console.WriteLine($"Search {search.Id} is complete");
}
catch (InsufficientCreditsException)
{
    Console.WriteLine("Out of credits");
}
catch (RateLimitException e)
{
    Console.WriteLine($"Rate limited; retry after {e.RetryAfter?.TotalSeconds} seconds");
}
catch (AlsoAsked.ValidationException e)
{
    foreach (var fieldError in e.FieldErrors)
    {
        Console.WriteLine($"{fieldError.Field}: {fieldError.Message}");
    }
}
catch (AlsoAskedException e)
{
    Console.WriteLine($"{e.Message} (request ID {e.RequestId ?? "none"})");
}
```

Write `AuthenticationException`, `ValidationException` and `ConfigurationException` with the namespace, as above: .NET
has its own types with those names.

| Exception | When |
|---|---|
| `ApiException` | The API answered with an error; `StatusCode` has the HTTP status. Its subclasses include `AuthenticationException`, `InsufficientPlanException`, `InsufficientCreditsException`, `ValidationException`, `NotFoundException`, `RateLimitException` and `ServerException`. |
| `ApiConnectionException`, `ApiTimeoutException` | No response arrived. |
| `SearchOutcomeUnknownException` | A search was sent but no answer came back, so it may exist. See the next section. |
| `SearchWaitTimeoutException` | The search is still running. Carry on with `WaitForSearchAsync(e.SearchId)`. |
| `ConfigurationException`, `InvalidArgumentException` | The key, an option or an argument is wrong; nothing was sent. |

The SDK already retries connection failures, 5xx responses and short rate-limit waits, twice by default. The rate limit
is 200 requests per rolling 5 minutes, per API key and per IP address. Every exception has `Retryable` and, for
support, `RequestId`. When a poll fails inside `PerformSearchAsync`, the search already exists: the exception has its
`SearchId`, `Retryable` is `false` whatever the type, and the message says to call `WaitForSearchAsync(e.SearchId)`
and not to perform the search again.

## Retrying without paying twice

A search costs credits, so never send one twice by accident. Create an idempotency key, keep it with the work (the
queue job, the database row), and pass it every time that work runs:

<!-- snippet: idempotency_key -->
```csharp
using AlsoAsked;

var client = AlsoAskedClient.FromEnvironmentVariables();
string[] terms = ["When to plant out broad beans?"];

// Once, when you create the job. Store it with the job.
var key = client.NewIdempotencyKey();

// Each time the job runs. A repeat returns the search the key created and doesn't charge again.
var search = await client.PerformSearchAsync(terms, new SearchOptions { IdempotencyKey = key });
Console.WriteLine($"Search {search.Id}: {search.Status}");
```

A key works for 24 hours, and the terms (in the same order) and the options must be the same each time. If you didn't
pass a key and get a `SearchOutcomeUnknownException`, the exception has the key the SDK generated: send the same search
again with `e.IdempotencyKey` rather than starting a new one.

## Configuration

`FromEnvironmentVariables()` takes these as an `AlsoAskedClientOptions`, and so does
`new AlsoAskedClient(apiKey, options)`. Durations are `TimeSpan` values.

<!-- snippet: configuration -->
```csharp
using AlsoAsked;

var client = AlsoAskedClient.FromEnvironmentVariables(
    // Production: leave MaxRetries at its default; 0 turns the client's retries off, so CI sees errors at once.
    new AlsoAskedClientOptions { Environment = ApiEnvironment.Sandbox, MaxRetries = 0 }
);
var account = await client.GetAccountAsync();
Console.WriteLine($"Credits: {account.Credits}");
```

| Option | Default | What it does |
|---|---|---|
| `Environment` | from the key | Insist on `ApiEnvironment.Sandbox` or `ApiEnvironment.Live`; a key for the other one throws. Use it in tests. |
| `RequestTimeout` | 130 seconds | Total limit for each attempt, covering connecting, the response headers and reading the body. |
| `MaxRetries` | 2 | Automatic retries. 0 turns them off. |
| `MaxRetryWait` | 60 seconds | The longest rate-limit wait the SDK sleeps through before it throws instead. |
| `HttpClient` | one shared client | Your own `HttpClient`. Turn redirects off in it, or a redirect would send your API key to another host; its handler also decides response compression. |
| `BaseUrl` | from the key | Another server, such as a mock. `FromEnvironmentVariables()` also reads `ALSOASKED_BASE_URL`. |
| `UserAgentSuffix` | none | Text added to the `User-Agent` header. |
| `Logger` | none | An optional `Microsoft.Extensions.Logging.ILogger` that receives debug-level diagnostics, one per attempt, retry or response; it never includes your API key, webhook signing key, request or response bodies or full header maps. Exceptions from the logger are caught and ignored. |

Every method that calls the API takes a `CancellationToken` last, which bounds the whole call, retries included;
cancelling doesn't stop or refund a search. Every operation also takes a `RequestOptions` before the cancellation
token, with optional `RequestTimeout`, `MaxRetries` and `MaxRetryWait` overrides for that call; `PerformSearchAsync`
and `WaitForSearchAsync` also accept `WaitTimeout` there, 20 minutes by default. Each attempt's timeout is capped by
the call's remaining wait timeout and the cancellation token; after the response headers arrive, a response body read
also fails after 30 seconds without a byte.

Create one client and share it: with dependency injection, register it as a singleton. An `HttpClient` you pass keeps
its own redirect setting, so turn redirects off in it; its `Timeout` caps each attempt. The shared client lets the HTTP
stack negotiate and decode response compression. With `IHttpClientFactory`:

<!-- snippet: custom_http_client -->
```csharp
using System.Net;
using AlsoAsked;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

var builder = Host.CreateApplicationBuilder(args);

// Don't add a resilience handler (for example AddStandardResilienceHandler, which Aspire
// ServiceDefaults adds to every factory client): its 10-second attempt timeout is invisible to
// the SDK, cuts a synchronous one-term PerformSearchAsync POST short, and makes the SDK resend
// the search asynchronously. The SDK retries by the API's own rules.
builder
    .Services.AddHttpClient("alsoasked")
    .ConfigureHttpClient(http => http.Timeout = Timeout.InfiniteTimeSpan)
    .ConfigurePrimaryHttpMessageHandler(() =>
        new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            PooledConnectionLifetime = TimeSpan.FromMinutes(2),
            AutomaticDecompression = DecompressionMethods.All,
        }
    )
    .SetHandlerLifetime(Timeout.InfiniteTimeSpan);
builder.Services.AddSingleton(services =>
    AlsoAskedClient.FromEnvironmentVariables(
        new AlsoAskedClientOptions
        {
            HttpClient = services
                .GetRequiredService<IHttpClientFactory>()
                .CreateClient("alsoasked"),
        }
    )
);

// The factory logs every request at Information, with the URL; keep that out of this example's output.
builder.Logging.AddFilter("System.Net.Http.HttpClient", LogLevel.Warning);

using var host = builder.Build();
var client = host.Services.GetRequiredService<AlsoAskedClient>();
var account = await client.GetAccountAsync();
Console.WriteLine($"Credits: {account.Credits}");
```

## Testing

Use a sandbox key and `Environment = ApiEnvironment.Sandbox`, so a test can never spend live credits. To test without
the network, pass an `HttpClient` built on your own `HttpMessageHandler` as the `HttpClient` option. To test your
webhook handler, `WebhookSigner` in `AlsoAsked.Testing` signs a sample body the way AlsoAsked does:

<!-- snippet: sign_webhook -->
```csharp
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
```

## More

- [API documentation](https://developers.alsoasked.com): the endpoints, webhooks, rate limits and credits in full
- [Examples](https://github.com/AlsoAsked/also-asked-dotnet/tree/main/examples): complete programs for the calls above,
  the webhook handler and one catch for every exception
- [CHANGELOG.md](https://github.com/AlsoAsked/also-asked-dotnet/blob/main/CHANGELOG.md)
- [UPGRADE.md](https://github.com/AlsoAsked/also-asked-dotnet/blob/main/UPGRADE.md): what changed in 2.0 and how to
  update code written for 1.x
- Bugs and feature requests: [open an issue](https://github.com/AlsoAsked/also-asked-dotnet/issues). Help with your
  account: [alsoasked.com/contact](https://alsoasked.com/contact)
- [SECURITY.md](https://github.com/AlsoAsked/also-asked-dotnet/blob/main/SECURITY.md): reporting a security problem, the
  supported versions and verifying a release

This package follows semantic versioning and targets API v1.1. Only the latest major version gets fixes. MIT licence.
