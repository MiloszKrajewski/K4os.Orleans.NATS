# Proposal

## Why

Paket is only half in use: every `src/*` project already declares plain `PackageReference` items with inline versions, and only the Tests project still goes through `paket.dependencies` / `paket.lock` / `paket.references`. Paket lags behind new .NET releases, which holds the repo back after each release, and Rider's support for central package management is weak, so central management is not an alternative. The `dotnet-outdated` tool is already in `.config/dotnet-tools.json` and covers the "update to latest" workflow.

## What Changes

- Tests project declares its four test packages directly (`Microsoft.NET.Test.Sdk`, `xunit`, `xunit.runner.visualstudio`, `coverlet.collector`) at the versions currently locked in `paket.lock`, and no longer imports `.paket/Paket.Restore.targets`.
- Remove `paket.dependencies`, `paket.lock`, `paket.cmd`, `paket.sh`, `src/K4os.Orleans.NATS.Tests/paket.references`, and the `paket` entry in `.config/dotnet-tools.json`.
- The 11 packages listed in `paket.dependencies` but not referenced by any project (Serilog x4, `System.Reactive`, `System.Interactive`, `Microsoft.Extensions.*`) are dropped, not migrated.
- Build: drop `DotNet("paket restore")` from the Nuke build; fix the CI cache key that hashes the non-existent `.paket.lock`.
- Housekeeping: remove Paket entries from `.gitignore`, update the "stick to Paket" comments in `Directory.Build.props` / `Directory.Packages.props`, and replace the Paket line in `CLAUDE.md` with the `dotnet-outdated` workflow.
- Versions stay inline in each csproj (no central package management, no shared version properties) so `dotnet-outdated` can bump them.

Non-goals: bumping any package version, lock files (`packages.lock.json`), wrapping `dotnet-outdated` in a build target.

## Capabilities

### New Capabilities
<!-- None: tooling-only change. -->

### Modified Capabilities
<!-- None: no spec-level behavior changes; `skip_specs: true` is set. -->

## Impact

- `src/K4os.Orleans.NATS.Tests/*.csproj` and `paket.references`
- Repo root: `paket.*`, `.config/dotnet-tools.json`, `.gitignore`, `Directory.Build.props`, `Directory.Packages.props`, `CLAUDE.md`
- `.nuke/build/Program.cs`, `.github/workflows/continuous.yml`
- Local-only: `.paket/` and `paket-files/` (gitignored) can be deleted
- No runtime or public API impact; the solution must still build and the tests still run.
