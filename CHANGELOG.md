# Changelog

All notable changes to this project that its users need to know about are documented in this file. The format is based
on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and this project follows
[Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [Unreleased]

## [2.0.2] - 2026-12-18

### Changed

- Built against contract-v7.0.7, whose only change is to the options tables of the developer docs. The SDK's
  behaviour is the same as in 2.0.1.

## [2.0.1] - 2026-12-18

### Fixed

- The bulk search example resends a batch once after an unknown outcome, keeps a batch still running after the wait
  and goes on, and no longer throws when the rate-limit reset has already passed.
- The 2.0.0 notes and the upgrade guide now say that only `WaitTimeout`, not a cancelled `CancellationToken`, ends the
  wait after a `429` with `ApiTimeoutException`.

## [2.0.0] - 2026-12-17

### Added

- `AlsoAskedClientOptions.Logger` takes a `Microsoft.Extensions.Logging.ILogger` and logs one debug message per
  attempt, retry or response. It never logs keys, bodies or headers, and exceptions it throws are ignored.
- `RequestOptions`, with per-call `WaitTimeout`, `RequestTimeout`, `MaxRetries` and `MaxRetryWait` overrides.

### Changed

- **Breaking:** Every operation takes an optional `RequestOptions` before the `CancellationToken`. The `waitTimeout`
  parameter of `PerformSearchAsync` and `WaitForSearchAsync` moves to `RequestOptions.WaitTimeout`; other operations
  reject it.
- **Breaking:** `RequestTimeout` now defaults to 130 seconds for every operation (it was 30 seconds except for a
  synchronous one-term `PerformSearchAsync`) and covers the whole attempt, body included.
- **Breaking:** `Webhooks.VerifyAsync` caps the body at 32 MiB by default, down from 1 GiB; pass `maxBodyBytes` for
  larger deliveries.
- **Breaking:** Webhook bodies created through API v1 are rejected with `WebhookMalformedBodyException`.
  `WebhookFormat.V1` is removed, and `WebhookEvent.EventId` is non-null.
- **Breaking:** The assembly version is 2.0.0.0, so code built against 1.x must be recompiled.
- **Breaking:** The SDK no longer asks for or decodes gzip itself; the HTTP handler does. An injected `HttpClient`
  gets compressed responses only if its handler sets `AutomaticDecompression`.
- **Breaking:** Webhook verification checks the timestamp before the signature, so a delivery that is both expired and
  wrongly signed fails with `TimestampOutsideTolerance` instead of `SignatureMismatch`. That reason no longer means the
  request was authentic.
- **Breaking:** When `WaitTimeout` cuts short the wait after a `429`, the call raises `ApiTimeoutException` instead of
  `RateLimitException`. A cancelled `CancellationToken` still throws `OperationCanceledException`.
- The package now depends on `Microsoft.Extensions.Logging.Abstractions` 8.0.0 or later, and its netstandard2.0 build
  also on `Microsoft.Bcl.TimeProvider`.
- An exception from `PerformSearchAsync` after the search was created is no longer retryable. Its message says to call
  `WaitForSearchAsync` instead, so you don't pay for a second search.
- A retried `DeleteSearchAsync` that gets `not_found` no longer sends a confirming `GET` before succeeding.
- A poll that keeps getting `429` without `Retry-After` now backs off up to 8 seconds instead of retrying about
  every second.
- Response text and headers from the server are no longer redacted. The SDK still keeps API and signing keys out of
  its own messages, logs and string forms.

### Removed

- **Breaking:** `AlsoAskedClient` no longer implements `IDisposable`; it owns no connection to close.
- **Breaking:** `Search.IsDeleted` and `SearchSummary.IsDeleted`; use `Deleted`.

### Fixed

- A response field of the wrong type, or a number that doesn't fit its field, reads as missing instead of failing the
  whole response.
- An injected `HttpClient`'s `Timeout` now limits each attempt, and a short one makes a one-term `PerformSearchAsync`
  start asynchronously instead of timing out.
- An unsigned or expired webhook delivery over the size cap is rejected as a verification failure without reading
  the body.
- A call that ends before sending anything says "No request was sent".
- `SearchInputs.Terms` is read-only.
- Ray IDs from Cloudflare error bodies are also recorded on `3xx` and undecodable responses.

## [1.0.0] - 2026-12-13

The first stable release of the .NET SDK, built against the AlsoAsked API v1.1 and `contract-v1.3.3`. Nothing in the
public API changes since `1.0.0-beta.1`, and the README no longer says the names may change.

## [1.0.0-beta.1] - 2026-12-13

The first beta of the .NET SDK, built against the AlsoAsked API v1.1 and `contract-v1.3.3`. It claims the `AlsoAsked`
package on nuget.org; NuGet hides pre-releases from default installs until 1.0.0.

### Added

- Initial release.
