# Upgrading from 1.x to 2.0

Version 2.0 targets the same AlsoAsked API v1.1 and keeps the same client shape, but changes several public signatures
and defaults. This guide covers what to change in code written for 1.x.

## Per-call overrides: `RequestOptions`

In 1.0, only `PerformSearchAsync` and `WaitForSearchAsync` took a per-call override: the positional `waitTimeout`.
That parameter is gone, and every operation that calls the API now takes an optional `RequestOptions` object
before the cancellation token; the cancellation token stays last. `RequestOptions` also carries per-call
`RequestTimeout`, `MaxRetries` and `MaxRetryWait` overrides, which 1.0 had only on `AlsoAskedClientOptions`.

Before (1.0.0):

```csharp
var search = await client.PerformSearchAsync(
    terms,
    new SearchOptions { Depth = 2 },
    waitTimeout: TimeSpan.FromMinutes(2),
    cancellationToken: cancellationToken
);
var account = await client.GetAccountAsync(cancellationToken);
```

After (2.0):

```csharp
var search = await client.PerformSearchAsync(
    terms,
    new SearchOptions { Depth = 2 },
    new RequestOptions { WaitTimeout = TimeSpan.FromMinutes(2) },
    cancellationToken
);
var account = await client.GetAccountAsync(new RequestOptions(), cancellationToken);
```

`WaitTimeout` is accepted only by `PerformSearchAsync` and `WaitForSearchAsync`; setting it on any other operation
throws `InvalidArgumentException` before sending. `RequestTimeout`, `MaxRetries` and `MaxRetryWait` are accepted by
every operation that calls the API.

## The `CancellationToken` is no longer the next positional argument

This is the most common compile break. In 1.0 the cancellation token was the next positional argument after an
operation's own parameters, so this compiled:

```csharp
var account = await client.GetAccountAsync(ct);
var search = await client.GetSearchAsync(searchId, ct);
```

In 2.0 `RequestOptions` comes before the cancellation token, so passing a `CancellationToken` in that position no
longer compiles. Pass the token by name, or pass an empty `RequestOptions` before it:

```csharp
// Named token.
var account = await client.GetAccountAsync(cancellationToken: ct);
var search = await client.GetSearchAsync(searchId, cancellationToken: ct);

// Or an empty RequestOptions in the new position.
account = await client.GetAccountAsync(new RequestOptions(), ct);
search = await client.GetSearchAsync(searchId, new RequestOptions(), ct);
```

The same applies to `DeleteSearchAsync`, `ListSearchesAsync`, `IterateSearchesAsync` and `StartSearchAsync`. For
`PerformSearchAsync` and `WaitForSearchAsync`, 1.0's next positional argument was `waitTimeout`; see the section above
for its replacement. Naming `cancellationToken:` works for every operation.

## Logger: `Microsoft.Extensions.Logging.ILogger`

`AlsoAskedClientOptions.Logger` is a new option in 2.0; 1.0 had no logger option. It takes a
`Microsoft.Extensions.Logging.ILogger`. Diagnostics are written at debug level, one line per attempt, retry or
response; they never include the API key, webhook signing key, request or response bodies, or full header maps.
Exceptions thrown by the logger are caught and dropped, so a logger never changes a call's outcome.

```csharp
using Microsoft.Extensions.Logging;

var options = new AlsoAskedClientOptions { Logger = loggerFactory.CreateLogger("AlsoAsked") };
```

To keep logging off, leave `Logger` unset or pass `Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance`.

## `Dispose` is gone

`AlsoAskedClient` no longer implements `IDisposable`, so remove `using var client = ...` and `client.Dispose()`
where you only use it to close the SDK. An `HttpClient` you injected is still yours to dispose.

## Timeouts

`RequestTimeout` now defaults to 130 seconds for every operation; in 1.0 only the synchronous `PerformSearchAsync`
POST got 130 seconds and every other request got 30 seconds. It is a total per-attempt limit covering connecting, the
response headers and reading the body. The 30-second body-inactivity limit is unchanged. If your code relied on the
30-second timeout for GETs, set `RequestTimeout` explicitly.

When `WaitTimeout` cuts short the wait after a `429`, the call now raises `ApiTimeoutException`; 1.0 raised the
`RateLimitException`. If you catch `RateLimitException` around calls with a `WaitTimeout`, catch `ApiTimeoutException`
too. A cancelled `CancellationToken` throws `OperationCanceledException`.

## Compression with an injected `HttpClient`

1.0 asked for gzip and decoded it itself. 2.0 leaves compression to the HTTP handler: the client the SDK creates
enables it, but an `HttpClient` you inject gets compressed responses only if its handler sets
`AutomaticDecompression`:

```csharp
var http = new HttpClient(new SocketsHttpHandler { AutomaticDecompression = DecompressionMethods.All });
```

Without it, large search responses arrive uncompressed. If your handler adds an `Accept-Encoding` header without
decompressing, responses fail with `UnexpectedResponseException`.

## Webhooks

### API v1 webhook bodies are rejected

In 1.0, `Webhooks.Verify` and `Webhooks.VerifyAsync` accepted API v1 webhook bodies: bodies with no `event_id`,
`event_type` or `environment` and with the older query layout. They normalised the v1 layout and returned a
`WebhookEvent` with `Format` set to `WebhookFormat.V1` and `EventId`, `Type` and `Environment` all `null`.

2.0 decodes only API v1.1 bodies. A signed API v1 body that 1.0 accepted now raises
`WebhookMalformedBodyException`, including every webhook delivery for a search created through API v1. The v1
normalisation is gone, `WebhookFormat.V1` is removed (only `WebhookFormat.V11` remains), and
`WebhookEvent.EventId` is non-null.

To migrate:

- Remove branches on `WebhookEvent.Format` or `WebhookFormat.V1`; every event 2.0 returns is v1.1.
- Remove null checks and null-forgiving workarounds on `EventId`, and deduplicate on `EventId`.
- Catch `WebhookMalformedBodyException` and answer with a 2xx and a log line so AlsoAsked doesn't keep retrying, as
  the README handler does. A v1 body can no longer be read by this SDK; if you need the search, look it up with
  `GetSearchAsync`, reading the search `id` from the raw request body first.

### Other webhook changes

- `Webhooks.VerifyAsync` defaults to a 32 MiB (33,554,432-byte) cap instead of 1 GiB. Pass `maxBodyBytes` to accept
  larger deliveries; the raw-bytes `Webhooks.Verify` keeps no cap. The example handler also raises Kestrel's endpoint
  limit to match.
- The timestamp is now checked before the signature; 1.0 verified the signature first. A delivery that is both
  expired and wrongly signed now fails with `TimestampOutsideTolerance` instead of `SignatureMismatch`, so that reason
  no longer means the request was authentic.

## Removed members

- `Search.IsDeleted` and `SearchSummary.IsDeleted` are removed; use `Deleted`.
- `AlsoAskedClient.Dispose()` and `IDisposable` are removed.
- `WebhookFormat.V1` is removed.

## Assembly version

The strong-named assembly version is now 2.0.0.0. Projects that referenced `AlsoAsked` 1.x need to be recompiled
against 2.0; a 1.x binary can't load the 2.0 assembly in place.

## Also changed in 2.0

- A response field of the wrong type, or a number that doesn't fit its field, reads as missing instead of failing the
  whole response.
- An exception from `PerformSearchAsync` after the search was created is no longer retryable; call
  `WaitForSearchAsync` with its search ID instead.
- A poll that keeps getting `429` without `Retry-After` backs off up to 8 seconds.
