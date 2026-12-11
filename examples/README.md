# Examples

Each example is one complete program with one snippet region, built in CI against the SDK through a project
reference. Build them all with `dotnet build examples/Examples.slnx`. The README copies every region but
`handle_errors`.

| Example | Shows | Region |
|---|---|---|
| [`core/Quickstart`](core/Quickstart/Program.cs) | The README quick start: `FromEnvironmentVariables()`, `PerformSearchAsync`, every question per query. | `quickstart` |
| [`core/SearchOptions`](core/SearchOptions/Program.cs) | A search with a language, a region and a depth. | `search_options` |
| [`core/StartAndWait`](core/StartAndWait/Program.cs) | Start a search, then wait for it with a bound. | `start_and_wait` |
| [`core/SignWebhook`](core/SignWebhook/Program.cs) | Sign a sample webhook body for a test of your handler, then verify it; needs no server. | `sign_webhook` |
| [`core/IdempotencyKey`](core/IdempotencyKey/Program.cs) | Create the key before the call, keep it with the job and pass it on every run. | `idempotency_key` |
| [`core/Configuration`](core/Configuration/Program.cs) | `FromEnvironmentVariables()` with client options. | `configuration` |
| [`core/HandleErrors`](core/HandleErrors/Program.cs) | One catch per exception type, printing `RequestId`, `RayId` and `Retryable`. | `handle_errors` |
| [`core/CatchErrors`](core/CatchErrors/Program.cs) | The few catches most code needs, ending with the base class. | `catch_errors` |
| [`webhooks/aspnetcore-minimal-api`](webhooks/aspnetcore-minimal-api/Program.cs) | The README webhook handler for ASP.NET Core minimal APIs, with Kestrel's body limit raised per endpoint. | `webhook_aspnetcore` |

The rest of the shared example set comes with the first real bodies.
