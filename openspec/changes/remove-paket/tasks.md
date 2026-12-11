# Tasks

## 1. Tests project on plain PackageReference

- [x] 1.1 In `src/K4os.Orleans.NATS.Tests/K4os.Orleans.NATS.Tests.csproj` add `PackageReference` items with inline versions: `Microsoft.NET.Test.Sdk` 18.12.0, `xunit` 2.9.3, `xunit.runner.visualstudio` 4.0.1 and `coverlet.collector` 10.1.1 (take exact versions from `paket.lock`; the last two with `PrivateAssets=all`, as the default test template does). Verify with `dotnet restore src/K4os.Orleans.NATS.Tests`.
- [x] 1.2 Remove the `<Import Project="..\..\.paket\Paket.Restore.targets" />` line and delete `src/K4os.Orleans.NATS.Tests/paket.references`. Verify `dotnet build src/K4os.Orleans.NATS.sln` succeeds with no Paket files consulted.
- [x] 1.3 Run `dotnet test src/K4os.Orleans.NATS.Tests --filter "FullyQualifiedName~NatsIdTests"` (no Docker needed) and verify the tests are discovered and pass.

## 2. Remove Paket from the repo

- [x] 2.1 Delete `paket.dependencies`, `paket.lock`, `paket.cmd`, `paket.sh`, and remove the `paket` entry from `.config/dotnet-tools.json` (keep `run-script` and `dotnet-outdated-tool`). Verify `dotnet tool restore` succeeds and `dotnet tool list` shows no `paket`.
- [x] 2.2 Delete the local, gitignored `.paket/` and `paket-files/` directories and remove their entries from `.gitignore`. Verify `git status` shows no stray Paket files and a clean `dotnet build` still works from a fresh clone-like state (`git clean -xdn` shows nothing Paket-related).
- [x] 2.3 Remove `DotNet("paket restore");` from `.nuke/build/Program.cs`. Verify `./build.cmd` (full Nuke build) completes through restore and compile.
- [x] 2.4 Fix the cache key in `.github/workflows/continuous.yml` to hash `Directory.Packages.props` and `**/*.csproj` only (drop the non-existent `.paket.lock`). Verify the YAML still parses (e.g. `git diff` review, no other keys touched).

## 3. Docs and comments

- [x] 3.1 Update the "stick to Paket" comments in `Directory.Build.props` and `Directory.Packages.props` to say central package management is not used because Rider support is weak and versions are inline in each csproj. Verify `grep -ri paket Directory.*.props` returns nothing.
- [x] 3.2 Replace the Paket line in `CLAUDE.md` ("Package management uses **Paket**...") with: packages are plain `PackageReference` with inline versions; update with `dotnet tool run dotnet-outdated -u` (or `dotnet dotnet-outdated`). Verify `grep -ri paket CLAUDE.md README.md CHANGES.md` has no stale instructions (the `doc/research/journaling.md` mention may stay).

## 4. Integration check: compiling version

- [x] 4.1 From a clean tree (`git clean -xdf` of `bin/` and `obj/` only, after confirming nothing else is removed) run `dotnet restore`, `dotnet build src/K4os.Orleans.NATS.sln -c Release` and verify 0 errors.
- [x] 4.2 Run `dotnet test src/K4os.Orleans.NATS.sln` (Docker running) and verify the test suite passes as before the change.
- [x] 4.3 Run `dotnet tool run dotnet-outdated` (report only, no `-u`) and verify it lists the Tests project's packages, confirming the update workflow works with inline versions.
