# MigrationGuard

**Catch dangerous EF Core migrations before they reach production.** MigrationGuard analyzes your
migrations and fails the build when one contains an operation that is risky on a live database —
long locks, table rewrites, rolling-deploy breakage, or irreversible data loss.

It is the .NET equivalent of Ruby's [`strong_migrations`](https://github.com/ankane/strong_migrations),
which had no counterpart in the .NET ecosystem.

MigrationGuard analyzes the **EF Core semantic model** (`Migration.UpOperations`) — not source code,
not SQL. No Roslyn, no SQL parsing (see [ADR-001](docs/adr/ADR-001-analysis-layer.md)).

## Two ways to use it

### 1. Test assertion (recommended)

Add one line to your existing test project. This is the guaranteed path — the migrations assembly is
already loaded in the test process.

```csharp
using MigrationGuard.Testing;
using MigrationGuard.Core;

public class MigrationSafetyTests
{
    [Fact]
    public void Migrations_are_production_safe() =>
        MigrationCheck.Assert<AppDbContext>(o =>
        {
            o.Provider    = DbProvider.PostgreSql(version: 16);
            o.LargeTables = ["users", "events"];        // stricter rules apply
            o.Baseline    = "migrationguard.baseline.json";
            o.Severity("MC0009", Severity.Warning);      // tune per rule
        });
}
```

The assertion throws with a full report when any rule fires at **Error** severity. Warnings and info
are advisory (surface them via the CLI or `MigrationCheck.Analyze<T>()`).

> The entry point is `MigrationCheck`, not `MigrationGuard` — the latter collides with the library's
> namespaces at compile time (`CS0434`). See [ADR-003](docs/adr/ADR-003-entry-point-naming.md).

### 2. Global CLI tool

For CI pipelines that analyze a compiled assembly:

```bash
dotnet tool install --global MigrationGuard.Tool
dotnet migration-check \
    --assembly bin/Release/net8.0/MyApp.dll \
    --context AppDbContext \
    --config migrationguard.json \
    --format sarif        # text (default) or sarif for GitHub PR annotations
```

The CLI loads your compiled migrations assembly in an isolated `AssemblyLoadContext`
([ADR-002](docs/adr/ADR-002-assembly-loading.md)). It is best-effort by contract: if a migration
cannot be analyzed it is reported and the run fails safe (exit 2) rather than passing silently.

**Exit codes:** `0` clean · `1` violations at Error severity · `2` tool failure (bad args, load
failure, or an unanalyzable migration).

## Rule catalog

| Rule | Default severity | What it catches |
|------|------------------|-----------------|
| [MC0001](docs/rules/MC0001.md) | Error | Dropping a column/table (breaks old instances during rolling deploy) |
| [MC0002](docs/rules/MC0002.md) | Error | Renaming a column/table (drop+add for the running old version) |
| [MC0003](docs/rules/MC0003.md) | Error (PG) / Warning (SQL Server) | Creating an index (blocking build) |
| [MC0004](docs/rules/MC0004.md) | Error (PG) | Making a column NOT NULL (full table scan under ACCESS EXCLUSIVE) |
| [MC0005](docs/rules/MC0005.md) | Error (PG) | Changing a column type (table rewrite) |
| [MC0006](docs/rules/MC0006.md) | Warning (PG) | Adding a foreign key (validation under lock) |
| [MC0007](docs/rules/MC0007.md) | Warning | Data change (UPDATE/DELETE) mixed with schema change |
| [MC0008](docs/rules/MC0008.md) | Info | No `lock_timeout` on a large table |
| [MC0009](docs/rules/MC0009.md) | Warning | `Down` would destroy data that `Up` backfilled |
| [MC0010](docs/rules/MC0010.md) | Info | Raw SQL that cannot be analyzed |
| [MC0011](docs/rules/MC0011.md) | Warning | Adding a NOT NULL column with a default to a large table |

Every rule is **provider-aware**: a rule that does not apply to the configured provider stays silent.
Each rule's behavior is sourced from official documentation (postgresql.org / learn.microsoft.com);
where a database behavior could not be verified it is marked `⚠️ TODO` and kept conservative — the
tool never claims something is safe on an unverified fact.

## Providers

- **PostgreSQL** — fully modeled (all 11 rules).
- **SQL Server** — modeled conservatively: only behaviors verified against Microsoft docs. MC0003 is
  Warning (online index operations are edition-limited), and MC0004/MC0005/MC0006 stay silent because
  their safe paths are PostgreSQL-specific mechanisms — MigrationGuard would rather say nothing than
  invent an equivalent. See the rule docs for the current `⚠️ TODO`s.
- **Unknown / other** — only provider-agnostic rules (MC0001, MC0002, MC0007, MC0009, MC0010) run.

Both providers are covered end-to-end by real `dotnet ef`-generated fixture migrations.

## Configuration

`migrationguard.json`:

```json
{
  "provider": "postgresql",
  "providerVersion": 16,
  "largeTables": ["users", "events"],
  "severity": { "MC0009": "warning" },
  "baseline": "migrationguard.baseline.json"
}
```

**Baseline** — a JSON array of migration ids that predate adoption; they are skipped entirely:

```json
["20240101120000_InitialCreate", "20240115090000_AddOrders"]
```

**Escape hatch** — suppress a rule for a single migration (the reason keeps it auditable):

```csharp
[SafeToRun("MC0003", "table has 200 rows, verified 2026-07-12")]
public partial class AddUserIndex : Migration { }
```

## Packages

| Package | Purpose |
|---------|---------|
| `MigrationGuard.Annotations` | The `[SafeToRun]` attribute (netstandard2.0, zero deps) |
| `MigrationGuard.Core` | Analysis engine, rules, provider profiles, config |
| `MigrationGuard.Testing` | `MigrationCheck.Assert<TContext>()` |
| `MigrationGuard.Tool` | `dotnet migration-check` global tool |

## Building

```bash
dotnet build MigrationGuard.sln
dotnet test  MigrationGuard.sln
```

Requires the .NET 8 SDK. CI (build + test + pack) runs in [GitHub Actions](.github/workflows/ci.yml).

## License

MIT.
