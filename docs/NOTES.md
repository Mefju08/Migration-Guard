# MigrationGuard — running notes

Chronological decision log kept during implementation (per SPEC §8). Newest entries at the bottom of each phase.

## Phase 0 — SPIKE (assembly loading)

- **Toolchain**: .NET SDKs 8.0.423 / 9.0.316 / 10.0.x installed; runtimes for net8/9/10 present. `dotnet ef` global tool 10.0.2 (works against net8.0 / EF Core 8 & 9 projects). git 2.55.
- **Package ID check**: `dotnet package search MigrationGuard --exact-match` → *No results found*. The `MigrationGuard` NuGet ID is **free**. Proceeding with the name.
- **Spike location**: throwaway code lived in the session scratchpad (`phase0-spike/{target,target9,host}`), not committed — SPEC §7 allows throwaway code and §3 fixes the solution layout. The loader source and exact results are reproduced in `docs/adr/ADR-002-assembly-loading.md`.
- **Result**: ALC loading path **works**. Version mismatch (target newer than host) is the one real failure mode and is mitigable by redirecting the EF Core contract assemblies to the host's copy version-agnostically. Full findings + gate decision in ADR-002.
- **Gate decision**: proceed to Phase 1. The Tool (Phase 4) is viable, but `MigrationGuard.Testing` remains the guaranteed primary path. See ADR-002 §Decision.

## Phase 1 — Core engine + 3 rules

- **ADR-001** written (semantic model, not Roslyn/SQL).
- **Projects**: `MigrationGuard.Annotations` (netstandard2.0, only `[SafeToRun]`, zero deps), `MigrationGuard.Core` (net8.0, EF Core Relational 8.0.10), `MigrationGuard.Core.Tests` (xUnit 2.9.2, plain `Assert`). `Directory.Build.props` sets LangVersion latest / Nullable / TreatWarningsAsErrors / Deterministic / SourceLink / package metadata.
- **Rules**: MC0001 (DropColumn/DropTable, agnostic, Error), MC0002 (Rename column/table, agnostic, Error), MC0003 (CreateIndex, provider-aware, Error).
- **Provider-aware silence**: implemented via the profile, not a hardcoded "agnostic rules" list. `UnknownProviderProfile` answers every provider-specific capability conservatively (`IndexCreationBlocksWrites = false`), so provider-specific rules stay silent on unknown providers — matches SPEC §6 without inventing behavior.
- **MC0003 scope**: fires on every `CreateIndexOperation` on PostgreSQL. EF's model has no "concurrent index" (CONCURRENTLY cannot run in a transaction); a raw `CREATE INDEX CONCURRENTLY` shows up as a `SqlOperation`, not a `CreateIndexOperation`, so there is no false positive.
- **Engine responsibilities**: `[SafeToRun]` suppression, baseline skip and severity overrides are applied by `MigrationAnalyzer` (rules stay pure). Only `Error` counts toward `HasErrors` / exit code 1.
- **Config**: `ConfigLoader.Parse/Load` (System.Text.Json, reflection-based — no AOT here). `ConfigLoader.DefaultPostgreSqlVersion = 16` when the provider is named but the version is omitted. ⚠️ TODO(Phase 3): revisit this default once version-dependent rules (MC0011 etc.) exist — a high default can mask a rewrite risk on old PG; may switch to conservative or required.
- **Tests**: 26 passing. Each rule has triggering / non-triggering / (via engine) suppressed-by-SafeToRun coverage; plus baseline, severity-override, config-loader and reader tests.
- **SourceLink**: local builds emit 4 "repository has no remote" warnings (MSBuild task warnings, not compiler — not promoted by TreatWarningsAsErrors). Expected until a GitHub `origin` remote exists; resolved in CI (Phase 4). Adding the remote + push is the human's job (git policy).
- ⚠️ **Phase 2 decision to surface**: the headline API `MigrationGuard.Assert<AppDbContext>()` needs a type literally named `MigrationGuard`. The library uses `MigrationGuard.*` namespaces, so a `MigrationGuard` type + `MigrationGuard` namespace across referenced assemblies risks a CS0434 type/namespace conflict for consumers. Will verify empirically and present options (rename entry vs. relocate namespaces vs. global-namespace entry) at the Phase 2 boundary rather than silently deviating (per working rule 5).

## Phase 2 — Testing package + fixtures

_(pending)_

## Phase 3 — Remaining rules + docs

_(pending)_

## Phase 4 — CLI tool + CI

_(pending)_
