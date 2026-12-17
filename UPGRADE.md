# Upgrading from 1.x to 2.0

Version 2.0 targets the same AlsoAsked API v1.1 and keeps the same client shape, but changes several public signatures
and defaults. This guide covers what to change in code written for 1.x.

## Per-call overrides: `RequestOptions`

The positional `waitTimeout`, `requestTimeout`, `maxRetries` and `maxRetryWait` parameters are gone. Every operation
now takes a `RequestOptions` object before the cancellation token, and the cancellation token stays last.

Before:

```csharp
var search = await client.PerformSearchAsync(
    terms,
    new SearchOptions { Depth = 2 },
    waitTimeout: TimeSpan.FromMinutes(2),
    cancellationToken: cancellationToken
);
await client.GetAccountAsync(maxRetries: 0, cancellationToken: cancellationToken);
```

After:

```csharp
var search = await client.PerformSearchAsync(
    terms,
    new SearchOptions { Depth = 2 },
    new RequestOptions { WaitTimeout = TimeSpan.FromMinutes(2) },
    cancellationToken
);
await client.GetAccountAsync(
    new RequestOptions { MaxRetries = 0 },
    cancellationToken
);
```

`WaitTimeout` is accepted only by `PerformSearchAsync` and `WaitForSearchAsync`; setting it on any other operation
throws `InvalidArgumentException` before sending. `RequestTimeout`, `MaxRetries` and `MaxRetryWait` are accepted by
every operation.

## Logger: `Microsoft.Extensions.Logging.ILogger`

`AlsoAskedClientOptions.Logger` is now an `ILogger` instead of a callback. Diagnostics are written at debug level, one
line per attempt, retry or response; they never include the API key, webhook signing key, request or response bodies,
or full header maps. Exceptions thrown by the logger are caught and dropped, so a logger never changes a call's
outcome.

Before:

```csharp
var options = new AlsoAskedClientOptions { Logger = Console.WriteLine };
```

After:

```csharp
using Microsoft.Extensions.Logging;

var options = new AlsoAskedClientOptions { Logger = loggerFactory.CreateLogger("AlsoAsked") };
```

To keep logging off, leave `Logger` unset or pass `Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance`.

## `Dispose` is gone

`AlsoAskedClient` no longer implements `IDisposable`, so remove `using var client = ...` and `client.Dispose()`
where you only use it to close the SDK. An `HttpClient` you injected is still yours to dispose.

## Timeouts

`RequestTimeout` now defaults to 130 seconds for every operation; previously only the synchronous `PerformSearchAsync`
POST got 130 seconds and every other request got 30 seconds. It is a total per-attempt limit covering connecting, the
response headers and reading the body.

`bodyInactivityLimit` (30 seconds) now applies only after the response headers arrive, to gaps between body bytes; it
never covers the wait for headers. If your code relied on a 30-second limit for GETs, set `RequestTimeout` explicitly.

## Webhooks

- `WebhookFormat.V1` is removed. Only v1.1 bodies are decoded, and a body without `event_id` still raises
  `WebhookMalformedBodyException`.
- `WebhookEvent.EventId` is now non-null: remove null checks and null-forgiving workarounds.
- `Webhooks.VerifyAsync` defaults to a 32 MiB (33,554,432-byte) cap instead of 1 GiB. Pass `maxBodyBytes` to accept
  larger deliveries; the raw-bytes `Webhooks.Verify` keeps no cap. The example handler also raises Kestrel's endpoint
  limit to match.
- Out-of-window failures report that the timestamp is outside the allowed window; checking tolerance still runs before
  the signature, so the message no longer calls the request authentic.

## Removed members

- `Search.IsDeleted` and `SearchSummary.IsDeleted` are removed; use `Deleted`.
- `AlsoAskedClient.Dispose()` and `IDisposable` are removed.
- `WebhookFormat.V1` is removed.

## Assembly version

The strong-named assembly version is now 2.0.0.0. Projects that referenced `AlsoAsked` 1.x need to be recompiled
against 2.0; a 1.x binary can't load the 2.0 assembly in place.

## Also changed in 2.0

- Integer fields use the platform JSON decoder; fractions, wrong types and out-of-range numbers decode as missing, and
  coordinates still accept any finite number.
- Timestamps use the platform date-time parser, require an offset and convert to UTC.
- Response compression is negotiated and decoded by the HTTP stack; an unknown `Content-Encoding` left by the stack is
  an `UnexpectedResponseException` naming it.
- `Retry-After` and `Date` accept the three standard HTTP-date forms; rate-limit header integers are parsed as `long`
  with overflow unusable, and overflowing `Retry-After` seconds are unparsable.
- Base URLs are parsed as `System.Uri`; only non-https/non-loopback http, userinfo, a query or fragment, an empty path
  and a final `v1` segment are refused.
- Statuses 500 through 599 count as server errors; a poll that keeps getting `429` backs off up to 8 seconds.
