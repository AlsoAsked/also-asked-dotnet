# Examples

Each example is one complete program with one snippet region, built in CI against the SDK through a project
reference. Build them all with `dotnet build examples/Examples.slnx`.

| Example | Shows |
|---|---|
| [`core/Quickstart`](core/Quickstart/Program.cs) | The README quick start: `FromEnvironmentVariables()`, `PerformSearchAsync`, every question per query. |
| [`core/HandleErrors`](core/HandleErrors/Program.cs) | One catch per exception type, printing `RequestId`, `RayId` and `Retryable`. |
| [`webhooks/aspnetcore-minimal-api`](webhooks/aspnetcore-minimal-api/Program.cs) | The README webhook handler for ASP.NET Core minimal APIs, with Kestrel's body limit raised per endpoint. |

The rest of the shared example set comes with the first real bodies.
