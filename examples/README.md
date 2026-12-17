# Examples

Each example is one complete program with one snippet region, built in CI against the SDK through a project
reference. They live outside the main solution and are never packed. Framework and job libraries are pinned in
[`Directory.Packages.props`](Directory.Packages.props), never in the SDK's.

## Run them

Build them all with `dotnet build examples/Examples.slnx`. To run one against your account, set `ALSOASKED_API_KEY`
(a sandbox key spends no credits) and use `dotnet run --project examples/core/Quickstart`.

CI runs every example against the conformance mock server instead, with `mise run examples`
(`python3 tools/run_examples.py`). It builds the examples, opens an `example` session for each one, sets
`ALSOASKED_BASE_URL` to the session, and checks for exit code 0 and standard output equal to
[`expected/<name>.txt`](expected). It then starts the ASP.NET Core handler and has the mock server deliver a valid, a
tampered, a stale, an empty and an other-environment body to it. Useful flags:

- `python3 tools/run_examples.py quickstart safe_resend` runs only those examples.
- `--write` records the current output as the expected files.
- `mise run examples-overlimit` delivers a body above Kestrel's default 30,000,000 byte limit to the handler. CI runs
  it on pushes to `main` that touch the examples, the SDK, the tools, the snapshot or the build files, and by hand;
  release verify runs it too.

## Index

The Region column is the name of the `snippet:start` region in the file. The README copies the regions it marks and
`snippets.py check` keeps them in step.

### Operations and helpers

| Example | Shows | Region |
|---|---|---|
| [`core/Quickstart`](core/Quickstart/Program.cs) | The README quick start: `FromEnvironmentVariables()`, `PerformSearchAsync`, every question per query. | `quickstart` |
| [`core/GetAccount`](core/GetAccount/Program.cs) | `Credits`, `PlanCredits`, `PayAsYouGoCredits` and `Meta.RateLimit`. | `get_account` |
| [`core/PerformSearch`](core/PerformSearch/Program.cs) | One search with every search input set. | `perform_search` |
| [`core/SearchOptions`](core/SearchOptions/Program.cs) | A search with a language, a region and a depth. | `search_options` |
| [`core/StartAndWait`](core/StartAndWait/Program.cs) | Start a search, then wait for it with a bound. | `start_and_wait` |
| [`core/GetSearch`](core/GetSearch/Program.cs) | `GetSearchAsync`, then `ResultsDepthFirst()` to print every question. | `get_search` |
| [`core/DeleteSearch`](core/DeleteSearch/Program.cs) | `DeleteSearchAsync`. | `delete_search` |
| [`core/ListSearches`](core/ListSearches/Program.cs) | One page of the history, with the rate limit from its response. | `list_searches` |
| [`core/IterateSearches`](core/IterateSearches/Program.cs) | The whole history, resuming from the `RateLimitException`'s page. | `iterate_searches` |
| [`core/VerifyWebhook`](core/VerifyWebhook/Program.cs) | Raw bytes and headers, no framework, the key from `ALSOASKED_WEBHOOK_SIGNING_KEY`; needs no server. | `verify_webhook` |
| [`core/SignWebhook`](core/SignWebhook/Program.cs) | Sign a sample webhook body for a test of your handler, then verify it; needs no server. | `sign_webhook` |
| [`core/IdempotencyKey`](core/IdempotencyKey/Program.cs) | Create the key before the call, keep it with the job and pass it on every run. | `idempotency_key` |
| [`core/Configuration`](core/Configuration/Program.cs) | `FromEnvironmentVariables()` with client options. | `configuration` |
| [`core/CustomHttpClient`](core/CustomHttpClient/Program.cs) | The `IHttpClientFactory` form with a pooled `SocketsHttpHandler`, redirects off, decompression on and the client's timeout left to the SDK. | `custom_http_client` |

### Error handling

| Example | Shows | Region |
|---|---|---|
| [`core/HandleErrors`](core/HandleErrors/Program.cs) | One catch per exception type, printing `RequestId`, `RayId` and `Retryable`. | `handle_errors` |
| [`core/CatchErrors`](core/CatchErrors/Program.cs) | The few catches most code needs, ending with the base class. | `catch_errors` |
| [`core/SafeResend`](core/SafeResend/Program.cs) | Catch `SearchOutcomeUnknownException` and resend with its key before `RetryBefore`. | `safe_resend` |
| [`core/RetryLoop`](core/RetryLoop/Program.cs) | Your own retry loop, with the key created outside it. | `retry_loop` |
| [`core/RateLimits`](core/RateLimits/Program.cs) | `MaxRetryWait`, then `RateLimitException.RetryAfter`, then pacing from `Meta.RateLimit`. | `rate_limits` |
| [`core/TimeoutsAndCancellation`](core/TimeoutsAndCancellation/Program.cs) | `RequestTimeout`, a `CancellationToken`, and the key still known after a timeout. | `timeouts_and_cancellation` |
| [`core/WaitTimeout`](core/WaitTimeout/Program.cs) | Catch `SearchWaitTimeoutException`, then call `WaitForSearchAsync` again. | `wait_timeout` |

### Workloads

| Example | Shows | Region |
|---|---|---|
| [`jobs/background-service`](jobs/background-service/Program.cs) | A `BackgroundService` reading jobs that carry their idempotency key (`Microsoft.Extensions.Hosting`). | `queue_job` |
| [`serverless/lambda`](serverless/lambda/Program.cs) | A Lambda-style handler class, no Lambda package: `MaxRetryWait` zero, a deadline on each call, `StartSearchAsync` plus a webhook. | `serverless` |
| [`core/BulkSearch`](core/BulkSearch/Program.cs) | About 1,000 terms in batches, paced by `Meta.RateLimit`, with `NotifyWebhooks = false` and polling. | `bulk_search` |
| [`core/Testing`](core/Testing/Program.cs) | Your own code tested with a fake `HttpMessageHandler`, and a handler tested with `WebhookSigner` for a valid, a tampered, a stale and an other-environment event. | `testing` |

### Webhook handlers

| Example | Shows | Region |
|---|---|---|
| [`webhooks/aspnetcore-minimal-api`](webhooks/aspnetcore-minimal-api/Program.cs) | The README webhook handler for ASP.NET Core minimal APIs, with Kestrel's body limit raised per endpoint. | `webhook_aspnetcore` |
