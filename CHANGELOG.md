# Changelog

All notable changes to this project that its users need to know about are documented in this file. The format is based
on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and this project follows
[Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [Unreleased]

### Added

- `AlsoAskedClientOptions.Logger` accepts an optional logging hook for human-readable request diagnostics.
- Every operation accepts per-call `requestTimeout`, `maxRetries` and `maxRetryWait` overrides.

### Changed

- Integer fields now use the platform JSON decoder, so fractions, wrong types and out-of-range numbers decode as missing; coordinates still accept any finite number.
- Timestamps now use the platform date-time parser, require an offset and convert to UTC.
- Response compression is negotiated and decoded by the HTTP stack; a body still carrying an unknown encoding is an `UnexpectedResponseException` naming it.
- `Retry-After` and `Date` accept the three standard HTTP-date forms, and rate-limit header integers are parsed as `long` with overflow unusable.
- `requestTimeout` now bounds each whole attempt, including reading the body, and a body read fails after 30 seconds without a byte.
- Base URLs are parsed as `System.Uri`; only non-https/non-loopback http, userinfo, a query or fragment, an empty path and a final `v1` segment are refused.
- The netstandard2.0 asset now depends on `Microsoft.Bcl.TimeProvider` for its internal clock.
- **Breaking:** Webhook bodies created through API v1 are rejected with `WebhookMalformedBodyException`; v1 body normalisation is gone.
- **Breaking:** `Search.IsDeleted` and `SearchSummary.IsDeleted` are gone; use `Deleted`.
- A retried DELETE's typed `not_found` after an earlier no-response or 5xx is success without a confirming GET.
- A deadline or wait timeout while waiting on a known search raises `SearchWaitTimeoutException`, after an ambiguous search POST raises `SearchOutcomeUnknownException`, and otherwise raises `ApiTimeoutException`, including when a 429 sleep is cut.
- **Breaking:** `AlsoAskedClient` no longer implements `IDisposable` and has no `Dispose()`; it owns no connection to
  close.
- An exception from `PerformSearchAsync` after the search was created is no longer retryable. Its message says to call
  `WaitForSearchAsync` instead, so you don't pay for a second search.
- Only statuses 500 through 599 count as server errors, so a status of 600 or above is no longer retried.
- A poll that keeps getting `429` now backs off up to 8 seconds instead of retrying about every second.

### Security

- Server-supplied response text and headers are returned as received and no longer redacted; SDK keys still stay out of SDK-generated messages, logs and string forms, and transport causes are scrubbed.

### Fixed

- An unsigned or out-of-tolerance webhook body over the size cap now fails as a verification error and is not read.
- An injected `HttpClient`'s `Timeout` now limits each request attempt, and a short one makes a one-term
  `PerformSearchAsync` start asynchronously instead of being cut short.
- A response field of the wrong type decodes as missing instead of failing the whole response.
- Late sleeps during `409` conflicts raise `SearchOutcomeUnknownException` with the conflict message and never send
  an extra `POST`.
- A call that ends before sending anything says "No request was sent" in its message.
- `SearchInputs.Terms` is read-only.
- Ray IDs from Cloudflare error bodies are recorded when the `CF-Ray` header is missing.

## [1.0.0] - 2026-12-13

The first stable release of the .NET SDK, built against the AlsoAsked API v1.1 and `contract-v1.3.3`. Nothing in the
public API changes since `1.0.0-beta.1`, and the README no longer says the names may change.

## [1.0.0-beta.1] - 2026-12-13

The first beta of the .NET SDK, built against the AlsoAsked API v1.1 and `contract-v1.3.3`. It claims the `AlsoAsked`
package on nuget.org; NuGet hides pre-releases from default installs until 1.0.0.

### Added

- Initial release.
