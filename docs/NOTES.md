# MigrationGuard — running notes

Chronological decision log kept during implementation (per SPEC §8). Newest entries at the bottom of each phase.

## Phase 0 — SPIKE (assembly loading)

- **Toolchain**: .NET SDKs 8.0.423 / 9.0.316 / 10.0.x installed; runtimes for net8/9/10 present. `dotnet ef` global tool 10.0.2 (works against net8.0 / EF Core 8 & 9 projects). git 2.55.
- **Package ID check**: `dotnet package search MigrationGuard --exact-match` → *No results found*. The `MigrationGuard` NuGet ID is **free**. Proceeding with the name.
- **Spike location**: throwaway code lived in the session scratchpad (`phase0-spike/{target,target9,host}`), not committed — SPEC §7 allows throwaway code and §3 fixes the solution layout. The loader source and exact results are reproduced in `docs/adr/ADR-002-assembly-loading.md`.
- **Result**: ALC loading path **works**. Version mismatch (target newer than host) is the one real failure mode and is mitigable by redirecting the EF Core contract assemblies to the host's copy version-agnostically. Full findings + gate decision in ADR-002.
- **Gate decision**: proceed to Phase 1. The Tool (Phase 4) is viable, but `MigrationGuard.Testing` remains the guaranteed primary path. See ADR-002 §Decision.

## Phase 1 — Core engine + 3 rules

_(pending)_

## Phase 2 — Testing package + fixtures

_(pending)_

## Phase 3 — Remaining rules + docs

_(pending)_

## Phase 4 — CLI tool + CI

_(pending)_
