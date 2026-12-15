# Changelog

All notable changes to this project that its users need to know about are documented in this file. The format is based
on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and this project follows
[Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [Unreleased]

### Changed

- Only HTTP statuses 500 through 599 count as server errors: a response with status 600 or higher is no longer
  retried, and its error is not retryable when classified by status. A typed error body still chooses its class by
  its `status` type alone.
- A poll's 429 without a usable `Retry-After` now backs off by the number of 429s that poll has had in a row, so the
  wait doubles from about a second up to 8 seconds instead of staying at about a second for the whole wait. The count
  restarts after any other response, and a poll's 429s still don't count against `MaxRetries`.
- `PerformSearchAsync` now throws an exception with `Retryable` set to `false` when a poll fails after the search was
  created, whatever its type, because performing the search again would create and charge a second one. The exception
  has the `SearchId`, and its message gains the sentence "Search {id} was created. To keep waiting for it, call
  `WaitForSearchAsync("{id}")`; don't perform it again." before the request-ID sentence, except on a
  `NotFoundException`, whose search is gone from the history. `WaitForSearchAsync` and every
  other call keep the exception type's own `Retryable`.
- A `BaseUrl` with an empty port (`https://host:/v1.1`) now throws `ConfigurationException`, where `System.Uri` read
  it as the scheme's default port.

### Fixed

- `SearchOutcomeUnknownException` now uses the conflict (409) message whenever the call's last response was a typed
  `idempotency_key_in_progress` 409, including when a later attempt got no response; a later response of another
  kind uses the generic message.
- `StartSearchAsync` now throws `SearchOutcomeUnknownException` with the conflict message when a 409 conflict sleep
  returns late past its 15-second budget, instead of sending another POST that could return a search after the budget.
  `PerformSearchAsync` also keeps the conflict message when a 409 sleep returns late past `waitTimeout`.
- A call that ends before sending any request now ends its error message with "No request was sent, POST /search."
  instead of a sentence about a last attempt, so `PerformSearchAsync` with a `waitTimeout` of zero reports it.
- `SearchInputs.Terms` is read-only: casting it to `IList<string>` and changing it throws `NotSupportedException`, so
  the terms recorded on `SearchOutcomeUnknownException` no longer change.
- `IterateSearchesAsync` now throws `ConfigurationException` at once when called on a disposed client, before
  returning the enumerable; disposing during iteration still stops at the next page.
- An error now records a Cloudflare JSON error body's `ray_id` as a Ray ID when the response has no usable `CF-Ray`
  header, including redirects and every attempt of a retried request. `RayIds` lists one per attempt in order;
  `RayId` and the message use the last. A 2xx body's `ray_id` is ignored, and an empty, comma-joined or non-string
  `ray_id` counts as absent.

## [1.0.0] - 2026-12-13

The first stable release of the .NET SDK, built against the AlsoAsked API v1.1 and `contract-v1.3.3`. Nothing in the
public API changes since `1.0.0-beta.1`, and the README no longer says the names may change.

## [1.0.0-beta.1] - 2026-12-13

The first beta of the .NET SDK, built against the AlsoAsked API v1.1 and `contract-v1.3.3`. It claims the `AlsoAsked`
package on nuget.org; NuGet hides pre-releases from default installs until 1.0.0.

### Added

- Initial release.
