# Changelog

All notable changes to this project that its users need to know about are documented in this file. The format is based
on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and this project follows
[Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [Unreleased]

## [2.0.0] - 2026-12-17

### Added

- `AlsoAskedClientOptions.Logger` accepts a `Microsoft.Extensions.Logging.ILogger`; diagnostics are at debug level, one
  per attempt, retry or response, and never include keys, bodies or header maps. Logger exceptions are caught and
  ignored.
- `RequestOptions` carries per-call `WaitTimeout`, `RequestTimeout`, `MaxRetries` and `MaxRetryWait` overrides for every
  operation.

### Changed

- **Breaking:** Every operation now takes `RequestOptions` before the `CancellationToken`; `PerformSearchAsync` and
  `WaitForSearchAsync` use `RequestOptions.WaitTimeout`, and the other operations reject it.
- **Breaking:** `RequestTimeout` defaults to 130 seconds for every operation and limits each whole attempt, body
  included.
- **Breaking:** `Webhooks.VerifyAsync` defaults to a 32 MiB (33,554,432-byte) body cap; pass `maxBodyBytes` to accept
  larger deliveries.
- **Breaking:** `WebhookFormat.V1` is removed; only `WebhookFormat.V11` remains.
- **Breaking:** `WebhookEvent.EventId` is non-null.
- **Breaking:** `Search.IsDeleted` and `SearchSummary.IsDeleted` are gone; use `Deleted`.
- **Breaking:** `AlsoAskedClient` no longer implements `IDisposable` and has no `Dispose()`; it owns no connection to
  close.
- **Breaking:** Webhook bodies created through API v1 are rejected with `WebhookMalformedBodyException`; v1 body
  normalisation is gone.
- **Breaking:** The assembly version is now 2.0.0.0, so references to 1.x must be recompiled.
- Integer fields now use the platform JSON decoder, so fractions, wrong types and out-of-range numbers decode as
  missing; coordinates still accept any finite number.
- Timestamps now use the platform date-time parser, require an offset and convert to UTC.
- Response compression is negotiated and decoded by the HTTP stack; a body still carrying an unknown encoding is an
  `UnexpectedResponseException` naming it.
- `Retry-After` and `Date` accept the three standard HTTP-date forms; rate-limit header integers are parsed as `long`
  with overflow unusable, and overflowing `Retry-After` seconds are unparsable.
- Base URLs are parsed as `System.Uri`; only non-https/non-loopback http, userinfo, a query or fragment, an empty path
  and a final `v1` segment are refused.
- The netstandard2.0 asset now depends on `Microsoft.Bcl.TimeProvider` and `Microsoft.Extensions.Logging.Abstractions`;
  the net10.0 asset depends on `Microsoft.Extensions.Logging.Abstractions`.
- The minimum `Microsoft.Extensions.Logging.Abstractions` version is 8.0.0; 1.0.0 had no logging dependency.
- A retried DELETE's typed `not_found` after an earlier no-response or 5xx is success without a confirming GET.
- A deadline or wait timeout while waiting on a known search raises `SearchWaitTimeoutException`, after an ambiguous
  search POST raises `SearchOutcomeUnknownException`, and otherwise raises `ApiTimeoutException`, including when a 429
  sleep is cut.
- An exception from `PerformSearchAsync` after the search was created is no longer retryable. Its message says to call
  `WaitForSearchAsync` instead, so you don't pay for a second search.
- Only statuses 500 through 599 count as server errors, so a status of 600 or above is no longer retried.
- A poll that keeps getting `429` now backs off up to 8 seconds instead of retrying about every second.
- Out-of-window webhook messages say the timestamp is outside the allowed window instead of calling the request
  authentic.
- The 30-second request timeout for non-synchronous requests is now 130 seconds; the 30-second body-inactivity limit
  is unchanged and applies only after the response headers.

### Security

- Server-supplied response text and headers are returned as received and no longer redacted; SDK keys still stay out of
  SDK-generated messages, logs and string forms, and transport causes are scrubbed.

### Fixed

- An unsigned or out-of-tolerance webhook body over the size cap now fails as a verification error and is not read.
- An injected `HttpClient`'s `Timeout` now limits each request attempt, and a short one makes a one-term
  `PerformSearchAsync` start asynchronously instead of being cut short.
- A response field of the wrong type decodes as missing instead of failing the whole response.
- Late sleeps during `409` conflicts raise `SearchOutcomeUnknownException` with the conflict message and never send an
  extra `POST`.
- A call that ends before sending anything says "No request was sent" in its message.
- `SearchInputs.Terms` is read-only.
- Ray IDs from Cloudflare error bodies are also recorded on `3xx` and decode-failure responses, and empty or
  comma-joined values are ignored.

## [1.0.0] - 2026-12-13

The first stable release of the .NET SDK, built against the AlsoAsked API v1.1 and `contract-v1.3.3`. Nothing in the
public API changes since `1.0.0-beta.1`, and the README no longer says the names may change.

## [1.0.0-beta.1] - 2026-12-13

The first beta of the .NET SDK, built against the AlsoAsked API v1.1 and `contract-v1.3.3`. It claims the `AlsoAsked`
package on nuget.org; NuGet hides pre-releases from default installs until 1.0.0.

### Added

- Initial release.
