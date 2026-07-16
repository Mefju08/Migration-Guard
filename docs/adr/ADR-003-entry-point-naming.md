# ADR-003 — Test-assertion entry point is `MigrationCheck.Assert<T>()`, not `MigrationGuard.Assert<T>()`

- **Status**: Accepted
- **Date**: 2026-07-16
- **Phase**: 2
- **Related**: SPEC §4 (public API sketch)

## Context

SPEC §4 sketches the primary UX as `MigrationGuard.Assert<AppDbContext>()`. That requires a type
named `MigrationGuard`. The library organizes its code under `MigrationGuard.*` namespaces
(`MigrationGuard.Core`, `MigrationGuard.Annotations`, `MigrationGuard.Testing`).

A type named `MigrationGuard` cannot coexist with a `MigrationGuard` namespace once a consumer
references both assemblies. Verified empirically with a three-project spike (a lib declaring
`namespace MigrationGuard.Core`, a lib declaring a global `class MigrationGuard`, and a consumer
calling `MigrationGuard.Assert<int>()`):

```
error CS0434: The namespace 'MigrationGuard' in 'LibCore' conflicts with the type 'MigrationGuard' in 'LibEntry'
```

The literal spec API is therefore not compilable alongside branded namespaces. This was surfaced to
the maintainer rather than worked around silently (working rule 5).

## Decision

The entry point is **`MigrationCheck.Assert<TContext>()`**, a static class in namespace
`MigrationGuard.Testing`:

```csharp
using MigrationGuard.Testing;

[Fact]
public void Migrations_are_safe() => MigrationCheck.Assert<AppDbContext>();
```

- Keeps the branded `MigrationGuard.*` namespaces (no rework of Phases 0–1).
- `MigrationCheck` mirrors the CLI command name `dotnet migration-check`, so the two entry points
  read consistently.
- Idiomatic .NET: a static façade whose name differs from the root namespace (cf. Serilog's `Log`
  in namespace `Serilog`).

Considered and rejected: (a) keep the literal `MigrationGuard.Assert` by moving all library code off
the `MigrationGuard.*` namespace prefix and exposing a global-namespace `MigrationGuard` type — off-brand
internal namespaces plus a global-namespace public type, more churn, less idiomatic.

## Consequences

- All docs/README use `MigrationCheck.Assert<T>()`.
- The name is a one-way-ish public API commitment for v1; changing it later is a breaking change for
  consumers. Chosen deliberately with the maintainer.
