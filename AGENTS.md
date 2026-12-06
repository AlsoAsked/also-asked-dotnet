# Agent instructions

The AlsoAsked .NET SDK (NuGet `AlsoAsked`, namespace `AlsoAsked`), built to the shared contract in
`conformance/CONTRACT.md`, whose `contract/names.json` is the source of truth for every public name. This build is a
signature-only stub: every body throws `NotImplementedException`.

- Run `mise install`, then `mise run check` (lint, analyzers, build, tests, pack with package validation, and the names
  check) before pushing; `mise run fmt` formats and regenerates. CI runs the same tasks.
- The .NET SDK version is exact in `global.json` (the lock files depend on its patch); a distro-packaged SDK without
  ASP.NET Core can't build the webhook example, so use Microsoft's build.
- Every public API change shows in `src/AlsoAsked/PublicAPI.Unshipped.txt` (RS0016/RS0017) and must match
  `names.json`; propose new names to the conformance repo rather than adding them here alone.
- Don't edit generated files: `src/AlsoAsked/Constants/Locales.cs` (run `python3 tools/generate_locales.py --write`),
  the README snippets (copied from `examples/` by `mise run fmt`), the shared blocks of `mise.toml`, `.editorconfig` and
  `.gitattributes`, `.vale.ini`, `biome.json`, and anything in `conformance/`.
- Never change `AlsoAsked.snk`: the strong-name key is part of the assembly identity.
