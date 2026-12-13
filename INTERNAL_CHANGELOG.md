# Internal changelog

The development history of this SDK: refactors, tests, tooling, CI and the other changes its users don't see. It
is written by hand, in the same commit as the change, in the format of [Keep a Changelog](https://keepachangelog.com/en/1.1.0/).
Anything a user of the SDK needs to know about goes in [CHANGELOG.md](CHANGELOG.md) instead.

## [Unreleased]

### Added

- `mise run conformance` and a `conformance results` CI job: the scenarios in process and through the mock server on
  both builds, then `conformance/tools/check_results.py` on each results file, so the release gate has a job that
  proves the results check passed (the `test` job runs the same check inside the coverage run).
- The conformance runner follows the corpus of contract v1.3.x: an expected `$absent`
  matches a missing key or a null at every level; a construction error is compared like a step error (`retryable`,
  `present`, `absent`, `messageNotContains`) and a failure reason opens with the key it failed on; `secretsAbsent` also
  searches the trimmed API key and the signing key of a step's webhook vector, and a step's value; the `marker-header`
  injected client in both passes; `scenarios/checker-vectors.json` runs through the runner's own checks; every file of
  `webhooks/vectors/` this SDK owes (the manifest's `vectors` with `onlyFor`) is reported as `webhook-vector/<name>`;
  the manifest's reset cases that .NET Framework can't hold are `requires` cases.
- The net481 workflow packs the library and runs the quickstart from the package in a .NET Framework 4.8.1 consumer
  (`tools/packaging_test.py --framework net481`), so the `netstandard2.0` asset is installed and run as a user gets it
  (F5 of the external review).
- The implementation behind the stub's signatures: the client with its eight methods, retries, waiting, the history
  iterator, errors and messages from the contract's templates, source-generated System.Text.Json wire shapes with
  mappers, the webhook check (constant-time compare per target framework) with v1 body normalisation, and
  `WebhookSigner`. Internals sit in `src/AlsoAsked/Internal/` by concern, behind seams (clock, sleep, randomness, key,
  transport) that only tests replace. The shared client uses `SocketsHttpHandler` with a 2-minute connection
  lifetime on net10.0 and `HttpClientHandler` on netstandard2.0, both on the HTTP stack's TLS defaults.
- The conformance runner in `tests/AlsoAsked.Tests/Conformance/`: every scenario in process on a virtual clock and
  through the mock server, the webhook vectors and the results check, plus unit tests for what scenarios can't see
  (gzip in four client configurations, an injected client's `Timeout`, secrets in string forms). One scenario case,
  `requests/secrets-redaction#injected`, is skipped for a reason in `conformance-skips.json`: the .NET default
  `HttpClient` follows the scripted 302 to an unresolvable host.
- Coverage: `mise run coverage` and `tools/check_coverage.py`, with the 90 % floor and 100 % on the webhook, retry and
  error files.
- The rest of the example set, a runner that runs every example against mock sessions (`tools/run_examples.py`,
  `mise run examples`), the `examples` CI job and a weekly over-limit webhook delivery.
- The packaging test (`tools/packaging_test.py`: the built package installed into a throwaway consumer that runs the
  quick start against a mock session, or from nuget.org with `--from-registry`), the memory budget
  (`tools/MemoryBudget`, release and weekly only), the sandbox smoke suite (`tools/SandboxSmoke`, a `smoke` CI job
  that skips below the credit and rate-limit thresholds), and the `net481` test project with its Windows workflow
  (`net481.yml`, dispatchable and callable from the release verify).
- `release.yml`: build, verify, attest, publish to nuget.org through the OIDC exchange with `--skip-duplicate`,
  finish (same bytes, then the draft release) and a non-blocking post-publish check. The `exchange` job stays,
  dispatch-only.
- A CodeQL workflow (`actions` and `csharp`, no build) now the repo is public, and a dispatch-only `release.yml`
  whose `exchange` job, in the `nuget` environment, trades the GitHub OIDC token for a nuget.org API key and
  pushes nothing. It proves the trusted-publishing policy before the first package; the tag-driven release
  jobs arrive with the .NET build. The first dispatch, run 48149870548 from `main` on 2026-12-08 with a
  temporary `main` rule on the `nuget` environment (removed again), got HTTP 200 and a short-lived key for
  the policy, so the policy accepts this repo, `release.yml` and `nuget`. The policy is still the
  7-day temporary kind until a publish gives nuget.org the repository and owner IDs; restart its window
  before the first push if it has lapsed.
- The conformance repo as a submodule at `conformance/`, pinned at a8d0825, with its shared mise tools, editor,
  line-ending, Vale, Biome and typos configuration.
- The signature-only stub of the `AlsoAsked` package for `net10.0` and `netstandard2.0`: the client, options,
  models, constants, exceptions, webhook helpers and `AlsoAsked.Testing.WebhookSigner`, every body throwing
  `NotImplementedException`. Strong-named with the committed `AlsoAsked.snk`, `AssemblyVersion` 1.0.0.0.
- The analyzers at `AnalysisLevel` 10.0-all with warnings as errors in CI, PublicApiAnalyzers, BannedApiAnalyzers,
  Meziantou.Analyzer, the StyleCop documentation rules, CSharpier, package validation in strict mode, and the
  generated locale constants.
- Tests on xUnit v3 and Microsoft.Testing.Platform, run against both builds.
- The names check: `tools/Surface` lists the public surface of the built assembly, and `mise run names` compares it
  with the conformance names table.
- The quick start, error-handling and ASP.NET Core minimal API webhook examples in `examples/Examples.slnx`, and the
  README draft whose snippets are copied from them.
- CI jobs `lint`, `test` and `names` on RunsOn, each running its mise task, and `AGENTS.md`.
- `global.json` pins the .NET SDK to exactly 10.0.115: the AOT analyzers' implicit `Microsoft.NET.ILLink.Tasks`
  reference follows the SDK's patch, so the lock files hold only for that SDK.
- `Webhooks.Verify` and `Webhooks.VerifyAsync` overloads that take string-valued headers
  (`IEnumerable<KeyValuePair<string, string>>`), so a `Dictionary<string, string>` passes directly, beside the generic
  overloads that take ASP.NET Core's request headers (triage C2). Tests and the C# 7.3 consumer check that both forms
  bind without a cast.

### Changed

- The README drops its pre-release notice for 1.0.0, and `mise run lint` runs `readme_check.py` without
  `--pre-release`.
- The conformance submodule moves to the contract-v1.3.3 tag (one added scenario, `startSearch` has no wait bound,
  which `cd91d3f` makes pass), and the runner adopts its rules: a `requires` condition
  leaves out only the passes the manifest's `conditions` give it (today the socket pass), reported as
  `notApplicable: {"socket": reason}`, so the in-process pass of every scenario and negative control runs, the 31
  cases .NET Framework used to drop and `requests/secrets-redaction#injected` included; the `method.close` and
  `helper.sampleWebhookBody` steps; a required request header sent more than once fails; `hasCause` and
  `searchInputsOmit` are checked, while `serialisedKeeps` and `serialisedDrops` aren't (.NET errors have no
  serialisation round trip); the defaults dump reads the resolved configuration of the client the runner built;
  a cancelled step no longer excuses an unconsumed exchange, in process or on the mock server; and the normalised
  dump truncates times to milliseconds. `ci-passed` now needs the `conformance results` job.
- The netstandard2.0 build's shared client sets `MaxConnectionsPerServer` to `int.MaxValue`, because .NET Framework
  limits a server to two connections and exempts loopback, so a test against the mock server can't show the limit
  (C1 of the external review). A probe test that connected to loopback proved nothing and is removed; the change rests
  on .NET Framework's documented default, and no test of it exists.
- xunit.v3 moves from 4.0.3 to 4.0.4, released 2026-12-04, past the cooldown (E2 of the external review).
- `WaitForSearchAsync` and the two stream `VerifyAsync` overloads put an argument error in the returned task, as
  every other asynchronous method does, instead of throwing before they return one (G6 of the external review). The
  stream form sizes its buffer from the stream's length, but only for a stream that can seek, so it helps a file or
  memory stream and not ASP.NET Core's request body. It deliberately doesn't use `Content-Length`: that header arrives
  before the signature check, so an unauthenticated request could force a large allocation (D4).
- The package's `FileVersion` follows `<Version>`, its description says `using AlsoAsked`, `Directory.Packages.props`
  names the advisories behind the two System.Text.Json pins taken inside the cooldown, `NuGet.config` clears the
  package sources to nuget.org and maps every id to it, the trimmer's IL2075 suppression is an
  `UnconditionalSuppressMessage`, the webhook overloads take their body cap from `Defaults`, and the search path is
  built in one place (E2, F1, F2, F8, F10, G3 and G4 of the external review).
- The packaging test publishes the consumer with Native AOT, warnings as errors, and runs the binary against the mock
  session (F6 of the external review). The injected-client timeout test allows 15 s rather than 5 s (F13).
- The README says what the `netstandard2.0` build can't do about DNS and what a resilience handler does to `Retry-After`
  (C2 and C3 of the external review).
- The memory budget is removed: `tools/MemoryBudget`, `tools/memory_budget.py`, the `memory-budget` and
  `health:memory` tasks and the release verify step. The over-limit delivery runs on a push to main that touches the
  examples, the library, the tools or the build files, instead of weekly.
- The net481 workflow runs on a push to main that touches code, tests, tools or build files, not weekly from the
  central health workflow.
- The conformance submodule moves to the contract-v1.1.19 tag.
- `System.Text.Json` and `Microsoft.Bcl.AsyncInterfaces` move from 10.0.15 to 10.0.16, released 2026-12-08, inside the
  7-day cooldown: 10.0.15 and older carry two high-severity advisories (GHSA-jhxf-6qff-p2jg, GHSA-mr7c-36pq-2g89)
  that the dependency audit fails on, and 10.0.16 is the first fixed version.
- The package version is `<Version>` in `Directory.Build.props`, where `conformance/ci/release/languages.json` reads it.
  Error properties have `internal set` accessors, so the error builders can fill them after construction.
- The README follows the new template of the conformance contract (v1.1.18): eleven short sections
  led by tasks. The rate-limit, large-body, blocking-time and network sections, the webhook delivery facts, the
  retry and queue-job notes and the .NET Framework binding-redirect notes leave it for the SDK's docs page and
  `examples/`; the supported versions and the release verification move to SECURITY.md. Its links to the changelog,
  the examples and SECURITY.md are absolute, because the README ships in the package without those files.
- Every runnable README block is still an example region. New, in `examples/Examples.slnx`: `core/SearchOptions`,
  `core/StartAndWait`, `core/CatchErrors`, `core/IdempotencyKey`, `core/Configuration` and `core/SignWebhook`. The
  README shows `catch_errors` where it showed `handle_errors`, which stays as an example. The one block that isn't a
  region is Configuration's IHttpClientFactory registration, a fragment; it becomes the `custom_http_client` region
  when that example arrives.
- The quick start matches the TypeScript SDK's: the term "how to brew coffee" with the language `en` and the region
  `gb`, and the same printed lines (`status:` in lower case for a term that didn't succeed).
- The conformance submodule moves from contract-v1.1.15 to the contract-v1.1.18 tag, which holds this template, its
  README check and the mock sessions of the new examples.
- The development history moved from `CHANGELOG.md` to this file. `CHANGELOG.md` now lists only the changes users of the SDK need to know about, starting with "Initial release".
- The conformance submodule moves to 234d219, the commit the contract-v1.0.0 tag will name.
- The conformance submodule moves to 8263dfc (contract-v1.1.15), whose contract says only a 409 with the
  `idempotency_key_in_progress` status is waited out as the idempotency conflict. The SDK is still a signature-only
  stub with no retry code, so there is no 409 handling to narrow yet. The shared `.gitattributes` and `.vale.ini`
  are synced.
- `AlsoAskedClient.Environment` is nullable: null when neither the `Environment` option nor the key prefix gives it.
- The conformance submodule moves to b29858b, whose names table lists this stub's names. `IterateSearchesAsync`'s
  `startPage` parameter is now `page` (`arg.page`), Biome checks `biome.json` again, and the quick start's inner
  `foreach` has braces now that the README check skips a lone `{`.
- The conformance submodule moves to fc35551, the names table with the owner's triage answers before the contract
  freeze.
- `AlsoAskedClientOptions` and `SearchOptions` properties have setters instead of `init` accessors, which C# 7.3
  (the .NET Framework default) can't set (CS8370). The client copies the options at construction, and each call
  copies its `SearchOptions`, so later changes don't affect them (triage C1). `tests/AlsoAsked.CSharp73`, a net481
  C# 7.3 library built against the netstandard2.0 build, keeps it so.
- The typed API errors of `contract/errors.json` are one table, `Internal/Errors/ErrorTypes.cs`: the class each wire
  type maps to, whether it proves a POST /search created nothing, and whether the type is retryable. It replaces three
  separate lists in `RequestErrors`, and a unit test compares the table with the contract file (Q15 of review 08).
- `ResponseMeta.With` replaces the two field-by-field copies of a response's metadata, in the error builder and in the
  search flow.
- Errors take what they carry in their constructors instead of through `internal set` properties (Q15 of review 08):
  `ErrorContext` (response metadata, `Retry-After`, search ID, retryability), `RequestHistory` and `ApiDetail` carry it
  from the builders, so an error is complete when it exists and its properties are get-only. `RateLimitException.WithPage`
  replaces the `Page` assignment in the history iterator.
- `Internal/Requests/Call.cs`, which held seven types, is split so each type has its own file (`RequestSpec.cs`,
  `Exchange.cs`, `Outcome.cs`, `RequestIdentity.cs`; the search types together in `SearchState.cs`), and
  `RequestSpec.IdempotencyKey` is two properties: `IdempotencyKeyHeader`, which only the POST /search builder sets and
  the attempt sends, and `MetaIdempotencyKey`, which a search's POST and polls carry into the metadata and errors, so
  the header no longer depends on the HTTP method (Q16 of review 08).
- The test hooks of `Seams` are one `ITestProbe? Probe` that stays null in production, replacing `ObserveConfig`; the
  unused `OnAttempt` and the dead `WebhookNow` are deleted (Q18 of review 08).
- The net481 job's first Windows run (Q8 of review 08, which found these changes of earlier commits without entries):
  - The results check runs every scenario and case that has no result yet, whatever order or parallelism the tests
    run in, because on a 4-core runner it had run before the scenario tests finished and found 246 problems.
  - The Windows job uses Python 3.12.10, the last 3.12 release with a Windows build.
  - `tests/AlsoAsked.Tests.Net481` has no lock file, because Windows and Linux restore it differently.
  - `InactivityStream` enforces the body inactivity limit itself, by racing each read against the limit, because the
    .NET Framework response stream ignores a cancellation token until the read completes (`wire/slow-body` returned a
    search instead of timing out).
  - `conformance-skips-net481.json` lists the cases .NET Framework can't observe, used by the runner when
    `ALSOASKED_NET481` is defined and by the net481 workflow's check: eight cases where `HttpWebRequest` resends a
    request after a connection reset without telling the caller, and the three obsolete `Retry-After` date forms its
    `HttpClient` parses and writes back before the SDK sees them.

### Fixed

- The packaging test's `--from-registry` mode restores from one `nuget.org` source. With a second source of the same
  URL, NuGet merged the two and the `*` mapping lost its source, so the Native AOT toolchain packages couldn't restore
  and the release's post-publish job failed on `1.0.0-beta.1`.
- `StartSearchAsync` has no wait bound of its own, as CONTRACT.md now says: only `PerformSearchAsync` and
  `WaitForSearchAsync` apply the 20-minute wait limit, so a `MaxRetryWait` above it no longer cuts a start's 429
  sleep (B3 of the external review). No conformance scenario covers it yet.
- The base URL's path rules also run on the path `Uri` rewrote (`/v1/.`, `/%761` and `/v1.1\\v1` all became `/v1`
  paths that were accepted). `IterateSearchesAsync` stops at the next page once the client is disposed. A wait doesn't:
  `PerformSearchAsync` polls through the same loop, and a check there would lose a search the caller has already paid
  for when the client is disposed during the POST. A `Content-Encoding` that only contains `gzip`
  (`gzip, br`) is named in the unexpected-response message instead of being read as gzip. A bound that passes after a
  429 asks whether the last attempt was a whole 429 (`LastSent`), not whether any earlier response was; no scenario can
  tell the two apart, because every bounded request is an ambiguous POST or a poll of a known search, which are
  decided before the 429 rule. `ErrorType.ProvesNoSearch` is deleted, unused. The README says an injected client keeps
  .NET Framework's connection limit (the second external review).
- The conformance runner maps contract-v1.3.2's "the HTTP stack gives the raw Date header text" to .NET Framework,
  whose headers rewrite an RFC 850 `Date`, so on .NET Framework it leaves out the socket passes of
  `rate-limits/retry-after-with-malformed-date-header#rfc850-date` and, under the resend condition,
  `clock/429-sleep-returns-late-after-ambiguous-post`.
- `WaitForSearchAsync`'s doc-comment example has the `wait_timeout` region's new comment, so the doc example
  test passes again.
- Webhooks follow contract v1.3.0: a v1 body keeps every query when the search's status is `success` (a query
  without results has a null status, which decodes to `""`), and other statuses keep `[]` or null; top-level copies
  are removed by multiset subtraction from the largest subtree down, so a root equal to a result nested under another
  root stays (a `HashSet` of nested results removed it); the signing key is refused when it is empty or its first or
  last character is a space or outside printable ASCII (`string.Trim` missed a BOM and U+001C); and a timestamp or
  signature header that is empty once trimmed is `missing_header`.
- A base URL is refused at construction when its last path segment is `v1` (the `v1BasePath` message), its path has
  an empty segment, its host is empty or not ASCII, its port is 0, or it has leading or trailing whitespace, which
  `System.Uri` trimmed; plain `http` is allowed only to `localhost`, a four-part `127.x.y.z` or `[::1]` as written, so
  `127.1` (which `Uri.Host` reads as 127.0.0.1) is refused. The checks read `Uri.OriginalString`.
- After `Dispose` every call throws `ConfigurationException` ("The client is closed") before sending anything, with the
  SDK's client and with an injected one.
- `WaitForSearchAsync`'s first GET waits for its headers as long as the request timeout, and the wait timeout doesn't
  cut its body read: with `waitTimeout` zero it gave up at once (a 1 ms time to headers). The `WaitTimeout` example
  now gets the complete search from that one read, as the other SDKs' examples do.
- A timestamp decodes only from an RFC 3339 date-time with `Z` or a numeric offset (`t` and `z` in lower case
  too), converted to UTC with its fraction truncated to ticks. A zone-less value, a date alone, another format, a
  date that doesn't exist or a value that isn't a string decodes as missing (the epoch, or null) instead of failing
  the call or being read as UTC; a decoded time no longer keeps its offset.
- Every 429 is a `RateLimitException`, whatever its body's type (an unknown type was an `ApiException` with
  `Retryable` false, yet retried); `ErrorType` keeps the raw type.
- `Retry-After` delta-seconds of any length are read as text, so a 400-digit value no longer overflows on .NET
  Framework, and every delay is clamped to 31536000 s before it is used and reported; a `Date` header that isn't an
  IMF-fixdate counts as absent, so the local clock measures an HTTP-date `Retry-After` instead of the value being
  dropped.
- A response header that occurs more than once counts as missing, and an `X-Request-Id` or `CF-Ray` holding a comma
  (repeats the stack joined) counts as missing; the HTTP transport passes each value of a repeated header as its own
  pair. `Idempotent-Replayed` is true when its value, trimmed of spaces and tabs, is `true` in any case.
- A `SearchOutcomeUnknownException` that a bound ends (a cut sleep, a 429 sleep that returns late, an exhausted
  conflict budget) has the last attempt's error as its `InnerException`, as one that runs out of retries has.
- The `PerformSearchAsync` and `StartSearchAsync` doc comments no longer say identical terms are merged: the server
  refuses them with a 422, and merges only terms that become equal once it trims them.
- A bound that passes right after a 429's sleep ends the call with that 429's `RateLimitException`, even when the sleep
  returned late and wasn't cut (B1); an attempt that ends the call draws no jitter, because the policy now draws only
  when the retry is slept (B2); `WaitForSearchAsync(id, TimeSpan.Zero)` sends one GET, then raises
  `SearchWaitTimeoutException`, or returns a search that is already complete (B4). The runner's virtual clock reads
  `clock.sleepOverrun`. The four scenarios are in contract v1.3.0 and later, which the pin covers, and unit tests cover
  them too.
- The `UnknownEndpointError` message is the body's message alone: the SDK no longer appends its own base-URL advice,
  which the API's message already gives.
- A webhook body whose `event_id` isn't a JSON string is a `WebhookMalformedBodyException`, like one whose `id` isn't.
- The GET that confirms a retried DELETE's `not_found` follows the GET retry policy with the call's `maxRetries`
  budget, so a 5xx or a reset on it is retried and a later `deleted: true` confirms the deletion.
- A 2xx whose `Content-Encoding` is neither gzip nor identity is an `UnexpectedResponseException` naming the encoding
  (never retried, and carrying the resend advice after an ambiguous POST), whatever the HTTP stack did with the bytes.
- `X-AlsoAsked-Credits`, `X-RateLimit-Limit` and `X-RateLimit-Remaining` beyond 2^53 - 1, `X-RateLimit-Reset` beyond
  253402300799, and credits that aren't digits (a negative number) count as missing headers, so the whole `RateLimit`
  or `Credits` is absent instead of a clamped value.
- A typed error body proves no search exists after a lost POST /search only on its own status (400 `invalid_body`, 402
  `insufficient_credits`, 422 `validation` or `idempotency_key_mismatch`): `invalid_body` on a 503 or
  `insufficient_credits` on a 404 now leave `SearchOutcomeUnknownError`, as in `startSearch` and `performSearch`.
- `Coordinates` has value equality; the lists on decoded models are read-only collections, so a caller can't cast one
  to `List<T>` and change what `WithMeta` shares with its copy; `WebhookSigner.SignWebhookForTesting` refuses a time
  before 1970, which `Webhooks.Verify` never accepts (D5, D7 and D8 of the external review). A timestamp with no offset
  is no longer read as UTC: contract v1.3.0 decodes it as missing (see the RFC 3339 entry below).
- An error without a response of its own (a timeout, a connection error, an unknown search outcome or a wait that ran
  out) takes the Ray ID, credits, rate limit and `Retry-After` of the request's last response, and `RequestId` is the
  last request ID the request saw even when the last response had none, as CONTRACT.md says; `Exchange` keeps that
  response and `RequestErrors.Answer` reads it in one place (A1 of the external review).
- `Search.IsComplete` is false for a `queueing`, `pending`, `running` or `fetching` search even when the server sent
  `queries`; only an unknown status falls back to whether they were sent (A2 of the external review).
- The constant-time MAC bans in `BannedSymbols.txt` named the generic `SequenceEqual` methods with single backticks,
  which the analyzer can't resolve, so a `SequenceEqual` on a MAC compiled without a warning; they use the
  double-backtick form now, and the file no longer calls the clock seam a `TimeProvider` (A3 of the external review).
- The README no longer says every method throws `NotImplementedException`, a sentence left from the signature-only
  build that the package page would have shown (Q2 of review 08). The README keeps only the pre-release line, because
  it ships as the nuget.org page, where "nothing is published yet" would be false (fix check Q2).
- A response an injected `HttpClient` got after following a redirect is judged by its final URL before its body is
  read, so a body that fails on the other host raises `UnexpectedResponseException` after one request instead of
  being retried as a connection failure with the key sent again (Q3 of review 08). Two unit tests cover it.
- `Meta` of `Search`, `Account` and `SearchPage` is excluded from their JSON, as the contract says, so a stored model
  holds no request metadata or idempotency key (Q4 of review 08).
- `SearchInputs.Options` returns a new copy on each get, as its documentation says, so editing it for a resend can't
  change the exception's recorded inputs; the safe-resend example sets the key on that copy (Q5 of review 08).
- Large bodies are copied less (Q7 of review 08): on .NET Framework the webhook MAC is fed in 80 KB chunks instead of
  one copy of the body; a verified webhook body is scanned once with `Utf8JsonReader` for its `event_id`, and a v1.1
  event is deserialised straight from the bytes (the `JsonNode` tree stays for v1 only); a gzip response is decoded
  from the receive buffer without a copy of the compressed bytes; and an error's body excerpt decodes at most 2,004
  bytes. `mise run memory-budget` for the 233.1 MB body: webhook (`Webhooks.VerifyAsync`, stream form) peak working set
  1785.8 MB in 1.61 s before and 783.2 MB in 1.29 s after; `GetSearchAsync` 925.2 MB in 0.88 s before and 937 to
  1030 MB in 0.85 s after (its path was not changed, and its peak moves between runs).
- The public doc comments carry what plan 2.6 and 2.17 ask for (Q9 of review 08): an `<example>` on each operation and
  helper, copied from the region of the matching `examples/core` program, and the worst-case blocking time under the
  defaults (152, 167 and 252 seconds, 1200 for a whole call) on each method and on `MaxRetryWait`. `DocCommentTests`
  recomputes the times from `defaults.json` as `conformance/tools/contract.py` does, and compares each example with its
  region in the XML documentation file.
- SECURITY.md has the support policy of the other SDKs (Q10 of review 08): the changelog check date, semantic
  versioning from 1.0.0, dropping an end-of-life runtime as a minor release, `[Obsolete]` deprecation with removal after
  six months, and the `gh attestation verify` command for the package attached to the GitHub release.
- `mise run release vX.Y.Z` runs `conformance/ci/release/release.py`, which checks the release preconditions before
  it pushes the tag (Q11 of review 08).
- The snippet check and the README writer run with the concept coverage and retry-comment checks (the stub step's
  `--no-coverage` is gone), and `mise run docs:check` compares the developer docs pages of the specification
  repository with the examples; it runs in the CI lint job and in `mise run check` (Q13 of review 08).
- The conformance runner's checks can fail (Q12 of review 08): the serialised form of a value is written with a resolver
  that leaves out only reflection members and cancellation tokens, and any other serialisation failure fails the check
  instead of being swallowed; a case in `conformance-skips.json` is reported as skipped by xUnit, not passed; a missing
  Python fails the socket pass and the results check when `CI` is `true`; and the secret-forms test of every exception
  type is the theory that builds each error through the real builders with a key-bearing request, since the old one
  built them from a message without the key.
- The release audit gates only the library (`dotnet restore src/AlsoAsked/AlsoAsked.csproj --force-evaluate`); the
  vulnerable packages of the test projects and tools are listed in the job summary and never block a release, as plan
  section 3 says (Q14 of review 08).
- `ModelFieldTests` reflects over each model and its wire DTO and compares them with the fields of
  `conformance/spec/models.json`, so a field added to one and not the other fails (Q17 of review 08).
- The weekly health run has its five tasks (Q1 of review 08): `health:memory`, `health:smoke`, `health:audit`,
  `health:newest` (`tools/newest.py` raises the runtime dependencies to the newest version past the 7-day cooldown in a
  temporary copy and runs the suite without lock files) and `health:examples` (the examples and the over-limit delivery
  on a temporary copy with regenerated lock files). `examples-overlimit.yml` is dispatch-only, and the `net481.yml`
  header says the central run calls it by checking out this repository.
- `ci.yml` runs the `smoke` job on a dispatch too, so a dispatched run isn't red; `release.yml`'s `build` job runs only
  for a pushed tag, not for a dispatch with a tag selected (Q20 and Q21 of review 08).
- `net481.yml` runs on a label without spot or retry, takes the version from `Directory.Build.props` and the contract
  tag from the submodule, so the two `check_results.py` arguments no longer come from the file being checked (Q22 of
  review 08). The results file takes the contract tag from `git -C conformance describe --tags --exact-match` and the
  run fails without one, instead of falling back to a literal tag; the test jobs fetch the submodule's tags (Q27 of
  review 08).
- `tools/check_package.py` fails on any file outside the allow-list and the Open Packaging Conventions files (Q23 of
  review 08).
- Doc comments: `ApiTimeoutException` no longer names the cancellation deadline, `BodyExcerpt` says 500 Unicode code
  points, and `Coordinates` documents its NaN and infinity rule in remarks instead of an `<exception>` it never throws
  (Q24 of review 08). `UnexpectedResponseException.BodyExcerpt` no longer says "null for a typed error", which this
  exception never is (fix check Q24). The `net481.yml` header says the central weekly run mirrors its steps instead of
  calling it (fix check R1).
- Dead and fragile code (Q25 of review 08): `ClientConfig` loses an unused parameter and a wrapper, `InactivityStream`
  loses an override that only called its base (CA1844 is suppressed with the reason), and the netstandard2.0 build
  looks up the properties of `HttpHeaders.NonValidated`'s items once.
- The project file's comment about the package says release.yml publishes it (Q26 of review 08).
- The README's ASP.NET Core webhook handler has tests of its own (Q28 of review 08):
  `examples/webhooks/aspnetcore-minimal-api.Tests` builds it with `WebApplicationFactory` and sends bodies signed by
  `WebhookSigner`: valid, tampered, stale, unsigned, other-environment and malformed. It is in `Examples.slnx`, and
  `tools/run_examples.py` runs it before the mock deliveries.
- `mise run check` and the CI test job run the suite once, through `coverage` (Q29 of review 08).
- The conformance submodule moves to contract-v1.1.22 (Q27 of review 08); `mise run fmt` changes nothing.
- The runner reads `requires` on a scenario as well as on a case and decides the conditions of CONTRACT "Runners"
  (`Corpus.RuntimeMeets`): the HTTP stack doesn't resend a request after a reset and gives the raw `Retry-After` text
  everywhere except .NET Framework, and the default `HttpClient` follows redirects, so a case that needs it is
  `not-applicable` with the condition as its reason. This replaces the skips: `conformance-skips-net481.json`, the
  `requests/secrets-redaction#injected` entry (`conformance-skips.json` is `[]`) and the net481 branch of the runner
  are gone, and `net481.yml` checks against `conformance-skips.json`. `RequirementTests` decides each condition for
  both settings and compares the not-applicable cases of .NET and of .NET Framework with the expected lists.
- An injected `HttpClient` that followed a redirect gets the contract's `UnexpectedResponseError.injectedRedirect`
  message, naming both hosts and that the key went to the other one; a plain 3xx the client returned keeps "redirects
  are never followed" (Q19 of review 08).
- A response with no content, which a handler returns on .NET Framework for `new HttpResponseMessage(...)`, is read as
  an empty body instead of failing with a `NullReferenceException` in the transport (found by the net481 run); two unit
  tests build such responses on every target.
- The netstandard2.0 build reads `HttpHeaders.NonValidated` through `HttpClientTransport.TryAddNonValidated`, which
  looks the item properties up once per type and returns false, adding nothing, when an item type lacks `Key` or
  `Value`, so the caller falls through to the parsed values as the comment says; `HeaderReflectionTests` covers the
  fallback (fix check Q25).
- The "followed a redirect from {sentHost} to {finalHost}" message is used only when the two hosts differ; a redirect
  to another path or port of the same host keeps "redirects are never followed" with the final URL. A unit test renders
  the template from `contract/errors.json` and compares it with the message (fix check R3).
- `health:examples` now upgrades something: `tools/newest.py --examples` raises every pin of
  `examples/Directory.Packages.props` (and the runtime dependencies) to the newest version past the 7-day cooldown in
  the temporary copy, regenerates the lock files and runs the examples and the over-limit delivery; deleting lock files
  alone restored the same graph (fix check R4).
- A `RateLimitException` from `IterateSearchesAsync` carries its page from where it is built: the iterator's requests
  pass the page through the request spec into `ApiDetail`, so the iterator rethrows the original exception with its
  stack trace instead of building a copy, and `RateLimitException.WithPage` and its private copy of the detail are
  gone (fix check R5). Tests cover the iterator's page and a plain list call's missing one.
- A signed webhook body that repeats a property, in either format, raises `WebhookMalformedBodyException`: the scan
  rejects a repeated top-level property (the `event_id` family included), the wire options reject a repeated known
  property deeper down in a v1.1 body, and the v1 tree's `ArgumentException` for a repeated one is caught and surfaced
  the same way (it escaped before); the v1 comment no longer claims more than the scan shows (fix check R6).
- The secret-forms theory covers every exception kind that exists (fix check R7): the 14 kinds it had, plus the plan,
  credits, bad-request, unknown-endpoint, method-not-allowed, key-mismatch and deleted-search errors through the real
  builders, and the three webhook exceptions, so the Q12 entry's claim about every exception type is true.
- Every `op.*` and `helper.*` row of `names.json` with a .NET member has an `<example>` on the member itself (review
  11, finding 1): the 13 members that had none (both `Verify` and `VerifyAsync` overloads, `IsComplete`, the two
  `IsDeleted`, `IsSuccess`, the three `ResultsDepthFirst`, `SignWebhookForTesting` and `SampleBody`) carry a region of
  an existing example that lists their concept, and the type-level examples of `Webhooks` and `WebhookSigner` are
  gone. `DocCommentTests` derives its member list from `names.json`, so a helper without an example, or one whose
  example isn't a region listing its concept, fails.
- A term with an unpaired UTF-16 surrogate is rejected with `InvalidArgumentException("terms")` before anything is
  sent, because the JSON writer would have replaced it with U+FFFD and charged for a term the caller didn't send;
  a valid pair passes unchanged (review 11, finding 2).
- The publish job of `release.yml` sets up the pinned .NET SDK (`actions/setup-dotnet`, `dotnet-version: 10.0.115`,
  no checkout) before the push, so the tool that holds the NuGet key isn't whatever `dotnet` the runner image ships
  (review 11, finding 3).
- `Webhooks.VerifyAsync` rejects a `maxBodyBytes` above 2,147,483,591 (the longest array, which the buffer holding the
  body can grow to) with `InvalidArgumentException("maxBodyBytes")` before reading, instead of failing with an
  `IOException` ("Stream was too long") at 2 GiB that a handler would answer with a 500; the doc comments say so
  (review 11, finding 4).
- The client's own API key is replaced with `[redacted]` in text that came from the server: the error message (typed,
  untyped, redirect, decode failure and the messages that carry request IDs), `BodyExcerpt`, `ContentType` and
  `Location`; the excerpt is scrubbed on a window wide enough that a key cut by its end lies after the excerpt.
  SECURITY.md says that the exception text of a caller's own handler is not scrubbed (review 11, finding 5).
- The resend sentence of `StartSearchAsync` names `PerformSearchAsync`, as the contract's `SearchOutcomeUnknownError`
  template and the exception's own message do, and a unit test checks both search methods' doc comments (review 11,
  finding 6a).
- A test runs the README's `IHttpClientFactory` pipeline (a named client with an infinite timeout, a primary handler
  that doesn't follow redirects, an endless handler lifetime) against a loopback server that answers 302 to another
  host: the call raises `UnexpectedResponseException` and the other host gets no connection
  (`ReadmeHttpClientFactoryTests`, review 11, finding 6b). `Microsoft.Extensions.Http` and
  `Microsoft.Extensions.DependencyInjection` 10.0.15 are pinned in `tests/Directory.Packages.props`, which imports the
  root file as the examples' does (the root file stays free of them, as plan section 2.17 says), for the net481 test
  project, which has no shared framework; the net10.0 projects get them from ASP.NET Core's.
- Scrubbing of the client's own API key covers the server's text only (fix check R3 and R1 of review 11): the
  response's header values, the typed body's message, error code, Ray ID and field errors, and the request and Ray IDs
  are passed through the scrubber where the error is built, so the SDK's own message text is never touched and a short
  key (a mock's `k`) leaves `PerformSearchAsync(... IdempotencyKey = ...)` intact; the status string that decides the
  error class is read before scrubbing. The excerpt takes its window from a bound that holds the first 500 code points
  of the scrubbed text plus one more key length, so a body of repeated keys leaves no part of one in it.
- `AlsoAskedException.ToString()` replaces the client's own API key with `[redacted]`, the cause chain included
  (fix check 11-5): the error builders hand each exception a scrubbing function in its `ErrorContext`, held in a private
  field that no property, serialisation or message exposes, so a handler of the caller's that quotes the request
  headers can't put the key in a log through the exception. A key under eight characters is left alone, because it
  would mangle the SDK's own text. The server-text scrub also covers the `Allow` header, the field errors and the
  `ErrorType` string. `PublicAPI.Unshipped.txt` gains the `ToString` override.
- Both `Webhooks.Verify` overloads carry the `verify_webhook` region as their example (401 for a rejected delivery, a
  2xx for a malformed body, the environment check), not the `sign_webhook` region (fix check R4). The example of
  `Result.ResultsDepthFirst` stays the `get_search` region, the only one that lists its concept; it shows the call in
  a comment, and changing the region would change the README, the expected output and the docs pages for one line.
- The factory test no longer waits a fixed 300 ms (a followed redirect would have reached the other host before the
  call returned) and shares the README pipeline's settings with the `CustomHttpClient` example: the handler of
  the tests' pipeline recycles connections as the README's does, and a test fails when the example's file lacks any
  step the test's pipeline builds (fix check R5). Running the example itself isn't possible in the test projects,
  which build for .NET Framework too and can't start another program from the repo.
- The publish job fetches the .NET SDK 10.0.115 itself (`dotnet-sdk-10.0.115-linux-x64.tar.gz` from Microsoft's download
  host) and checks it against a committed SHA-256, as it does `gh`, instead of `actions/setup-dotnet`, whose installer
  checks no hash; the hash is that of the file at the URL, and the file's SHA-512 equals the one in Microsoft's
  `releases.json` for 10.0 (fix check 11-3). A comment says why the key stays on the `dotnet nuget push` command line:
  the command takes it no other way short of storing it on disk, and the runner is ephemeral, the key short-lived and
  masked.
- The handler example's comment says in one line that deliveries reach 250 MB, so Kestrel's limit is raised for the
  endpoint and `VerifyAsync`'s 1 GiB cap stays, or valid events get a 413; the README snippet and the doc examples of
  `VerifyAsync` carry the same line (the eval's `large-body` finding: models wrote their own cap just under Kestrel's
  default).
- The `maxBodyBytes` parameter documentation and the remarks of both `Webhooks.VerifyAsync` overloads say that
  deliveries reach 250 MB, that a cap below the largest body fails valid events with `WebhookBodyTooLargeException` and
  a 413 which AlsoAsked retries for about 45 minutes, so the default of 1 GiB should stay, and that in ASP.NET Core
  Kestrel's 30,000,000-byte limit must be raised first (`[RequestSizeLimit]`, `DisableRequestSizeLimit` or
  `IHttpMaxRequestBodySizeFeature`). Documentation only.
- The README's webhook section says not to set a cap below `VerifyAsync`'s default, because a body over it fails a
  valid event with a 413 that AlsoAsked retries for about 45 minutes.
