# ADR-001 — Analyze the EF Core semantic model, not source or SQL

- **Status**: Accepted
- **Date**: 2026-07-16
- **Phase**: 1
- **Related**: SPEC §2, ADR-002 (how the model is loaded for the CLI tool), ADR-005 (how `Up` is run to locate
  each operation in the source)

## Context

MigrationGuard must decide, per migration, whether it contains an operation that is dangerous on
a production database. There are three layers at which we could inspect a migration:

1. **C# source** of the `Up`/`Down` methods (Roslyn syntax/semantic analysis).
2. **Generated SQL** (parse the DDL the provider would emit).
3. **The EF Core semantic model** — `Migration.UpOperations` / `DownOperations`, a
   `IReadOnlyList<MigrationOperation>` that EF Core itself builds by running `Up(MigrationBuilder)`.

## Decision

**Analyze the semantic model (layer 3).**

```csharp
var migration = (Migration)Activator.CreateInstance(migrationType)!;
migration.ActiveProvider = "Npgsql.EntityFrameworkCore.PostgreSQL";
IReadOnlyList<MigrationOperation> ops = migration.UpOperations; // public, lazily built
```

Rules pattern-match on operation subtypes (`AddColumnOperation`, `CreateIndexOperation`,
`AlterColumnOperation`, …) and their strongly-typed properties (`Table`, `Column`, `IsNullable`,
`OldColumn`, …).

## Rationale

**Why not Roslyn (source)?**
- The dangerous fact lives in the *shape of the operation*, not in the syntax. `migrationBuilder.AddColumn<int>(...)`
  can be spelled many ways; the operation object is canonical.
- Roslyn would re-derive, imperfectly, what EF Core already computed exactly. We would be reverse-engineering
  the builder semantics (defaults, provider column types, annotations) from syntax.
- Source is not always available at analysis time (the Tool sees a compiled DLL, ADR-002).

**Why not SQL parsing?**
- It moves the tool into the business of being a correct, provider-specific SQL parser for every provider and
  version — enormous surface, endless edge cases, exactly the maintenance sink the project wants to avoid.
- SPEC §8 forbids it outright ("Do not implement SQL parsing anywhere").
- The one place raw SQL appears is `SqlOperation`; its text is scanned, never parsed (SPEC §8). One shared scan
  splits on `;` outside literals and comments and looks at how each statement starts (MC0007, MC0009, and
  MC0010 for the statements the tool itself recommends). The rest are best-effort case-insensitive `Contains`
  checks (MC0008, the MC0010 hint), and MC0009 looks for a known table or column name as a whole
  word. SQL that MC0010 does not recognize is reported for manual review.

**Why the semantic model wins**
- It is EF Core's own public API, stable across versions (verified in ADR-002: `CreateTable`/`AddColumn`/
  `CreateIndex`/… are unchanged across EF Core 8 and 9).
- It is strongly typed — rules are simple, testable pattern matches over well-named properties.
- It is provider-parameterized via `ActiveProvider`, which lines up with the provider-aware rule design (SPEC §5, §6).
- Reading it requires no database (verified in ADR-002).

## Consequences

- The engine is a pure function of `(IReadOnlyList<MigrationOperation>, AnalysisContext)` — synchronous, no I/O
  (SPEC §8). Trivially unit-testable by hand-building operation lists.
- We are coupled to `Microsoft.EntityFrameworkCore.Relational`'s operation types. Acceptable: that is the
  contract EF Core commits to, and the same types are what generate the SQL that actually runs.
- Facts that are *not* visible in the operation model (e.g. row counts, whether a default is volatile) cannot be
  read from it. Those are supplied out-of-band: the `largeTables` config, provider version, and the rule facts
  policy (SPEC §5) which forces us to be conservative rather than invent behavior.
- Anything expressed only as raw SQL (`SqlOperation`) is intentionally under-analyzed and surfaced to the human
  (MC0010) rather than guessed at.
