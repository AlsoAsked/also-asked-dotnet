# Internal changelog

The development history of this SDK: refactors, tests, tooling, CI and the other changes its users don't see. It
is written by hand, in the same commit as the change, in the format of [Keep a Changelog](https://keepachangelog.com/en/1.1.0/).
Anything a user of the SDK needs to know about goes in [CHANGELOG.md](CHANGELOG.md) instead.

## [Unreleased]

### Added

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
