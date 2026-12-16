# Agent instructions

The AlsoAsked .NET SDK (NuGet `AlsoAsked`, namespace `AlsoAsked`), built to the shared contract in
`conformance/CONTRACT.md`, whose `contract/names.json` is the source of truth for every public name. The code layout:
the public surface is in `src/AlsoAsked/` (client, options, models, errors, `Webhooks`, `Testing/`); everything else is
under `src/AlsoAsked/Internal/` by concern (`Configuration` for defaults, seams and the resolved config, `Http` for
transport and replies, `Requests` for the retry loop and search flow, `Errors` for messages and error building,
`Decoding` for the wire shapes and mappers, `Validation`, `WebhookEvents`). Tests run the conformance scenarios in
process on a virtual clock and through the mock server (`tests/AlsoAsked.Tests/Conformance/`).

- Run `mise install`, then `mise run check` (lint, analyzers, build, tests, pack with package validation, and the names
  check) before pushing; `mise run fmt` formats and regenerates. CI runs the same tasks.
- `global.json` pins .NET SDK 10.0.115 and allows a newer 10.0.1xx patch; CI installs 10.0.115 because the lock files
  depend on its patch (refresh them with `dotnet restore --force-evaluate` after an SDK bump). A distro-packaged SDK
  without ASP.NET Core can't build the webhook example, so use Microsoft's build.
- Every public API change shows in `src/AlsoAsked/PublicAPI.Unshipped.txt` (RS0016/RS0017) and must match
  `names.json`; propose new names to the conformance repo rather than adding them here alone.
- Don't edit generated files: `src/AlsoAsked/Constants/Locales.cs` (run `python3 tools/generate_locales.py --write`),
  the README snippets (copied from `examples/` by `mise run fmt`), the shared blocks of `mise.toml`, `.editorconfig` and
  `.gitattributes`, `.vale.ini`, `biome.json`, and anything in `conformance/`.
- Never change `AlsoAsked.snk`: the strong-name key is part of the assembly identity.
- `CHANGELOG.md` is for people skimming a release: one short line per change, saying what changed for the user,
  with no edge cases, mechanism or test detail.
