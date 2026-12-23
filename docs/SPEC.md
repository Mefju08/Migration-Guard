# MigrationGuard — EF Core Migration Safety Analyzer

> **Spec for implementation.** This document is the single source of truth for the project.
> Written in English because it lives in the repo (`docs/SPEC.md`) of a public portfolio project.
> Work in phases. Do not skip Phase 0. Do not scaffold everything upfront.

---

## 1. What we are building

A tool that analyzes EF Core migrations **before they are merged** and fails the build
when a migration contains an operation that is dangerous on a production database:
long locks, table rewrites, rolling-deploy breakage, irreversible data loss.

Equivalent of Ruby's `strong_migrations`.

Two consumption modes:

1. **Test-assertion package** (`MigrationGuard.Testing`) — one line inside the user's
   existing test project: `MigrationGuard.Assert<AppDbContext>()`. This is the
   **primary, guaranteed-to-work path**, because the migrations assembly is already
   loaded in the test process.
2. **Global tool** (`migration-check`; as a local tool `dotnet migration-check`) — standalone CLI for CI pipelines.
   Loads the user's compiled migrations assembly via `AssemblyLoadContext`.
   This is the risky path — hence Phase 0.

## 2. Core technical approach

We analyze the **semantic model**, not source code and not SQL:

```csharp
Migration migration = (Migration)Activator.CreateInstance(migrationType)!;
migration.ActiveProvider = config.Provider;          // e.g. "Npgsql.EntityFrameworkCore.PostgreSQL"
IReadOnlyList<MigrationOperation> ops = migration.UpOperations;   // public API, lazily built
```

`MigrationOperation` subtypes we care about: `AddColumnOperation`, `DropColumnOperation`,
`RenameColumnOperation`, `RenameTableOperation`, `AlterColumnOperation`,
`CreateIndexOperation`, `AddForeignKeyOperation`, `SqlOperation`, `UpdateDataOperation`,
`DeleteDataOperation`, `DropTableOperation`.

No Roslyn. No SQL parsing. The rationale is recorded in ADR-001 (you will write it).

`MigrationLoader` does not read `UpOperations` itself: it runs the same `Up` with a `MigrationBuilder` that also
notes which statement added each operation, and reads file and line from the assembly's portable debug symbols.
A migration that overrides `UpOperations` is read through the property. Without usable symbols the analysis is
the same, only without locations (ADR-005).

## 3. Solution layout

```
MigrationGuard.sln
Directory.Build.props            # LangVersion latest, Nullable enable, TreatWarningsAsErrors,
                                 # deterministic build, SourceLink, package metadata
src/
  MigrationGuard.Annotations/    # netstandard2.0. ONLY [SafeToRun] attribute. Zero deps.
  MigrationGuard.Core/           # net8.0. Analysis engine, rules, provider profiles, config,
                                 # baseline. Depends on Microsoft.EntityFrameworkCore.Relational.
  MigrationGuard.Testing/        # net8.0. MigrationGuard.Assert<TContext>() + xUnit-friendly output.
  MigrationGuard.Tool/           # net8.0. Global tool (PackAsTool, ToolCommandName=migration-check).
                                 # System.CommandLine. ALC-based assembly loading.
tests/
  MigrationGuard.Core.Tests/     # xUnit. Unit tests: rules against hand-built operations.
  MigrationGuard.Fixtures/       # A real DbContext + ~12 real migrations (safe and unsafe ones),
                                 # generated with dotnet-ef, used as an end-to-end fixture.
  MigrationGuard.Tool.Tests/     # Integration: run the tool against Fixtures' compiled assembly.
  MigrationGuard.LockLab/        # Console program: measures on throwaway databases what operations lock.
  MigrationGuard.LockLab.Ef9/    # The transaction scenarios of the lab on EF Core 9 and 10.
  MigrationGuard.LockLab.Ef10/
  MigrationGuard.Evidence.Tests/ # Compares the rules with the recorded measurements, without Docker.
docs/
  SPEC.md                        # this file
  adr/ADR-001-analysis-layer.md  # and the later decisions
  rules/MC0001.md ... MC0010.md
  evidence/                      # The lock matrix and the measurements behind it (ADR-006).
README.md
.github/workflows/ci.yml         # build + test on push/PR
```

Code, comments, docs, commit messages: **English** (public portfolio repo).

## 4. Public API sketch

```csharp
// Testing package — primary UX
MigrationGuard.Assert<AppDbContext>();                     // throws with a report on violations
MigrationGuard.Assert<AppDbContext>(o =>
{
    o.Provider       = DbProvider.PostgreSql(version: 16);
    o.LargeTables    = ["users", "events"];                // stricter rules apply
    o.Baseline       = "migrationguard.baseline.json";
    o.Severity("MC0009", Severity.Warning);
    o.ReleaseRef     = Environment.GetEnvironmentVariable("RELEASE_REF"); // the version that runs on the database
    o.Report         = output.WriteLine;                   // the full report of every run, also a passing one
});

// CLI
// migration-check --assembly bin/Debug/net8.0/MyApp.dll \
//     --context AppDbContext --config migrationguard.json
```

Rule abstraction:

```csharp
public interface IMigrationRule
{
    string Id { get; }                 // "MC0003"
    IEnumerable<Diagnostic> Analyze(MigrationInfo migration, AnalysisContext ctx);
}
// MigrationInfo: migration id, type, UpOperations, DownOperations, [SafeToRun] attributes
// AnalysisContext: ProviderProfile, config, large-table list, TransactionOf(migration, op) — what runs in
//             the same transaction, each operation with its migration
// Diagnostic: RuleId, Severity, MigrationId, Message, SafeAlternative (short text), DocsLink,
//             Location (SourceLocation: FilePath, Line) — migration.LocationOf(op); when a rule leaves it
//             out, the engine uses migration.Location, the first line of Up
```

Escape hatch (in Annotations package):

```csharp
[SafeToRun("MC0003", "table has 200 rows, verified 2026-07-12")]
public partial class AddUserIndex : Migration { }
```

The reason is mandatory: with a blank one the attribute suppresses nothing and the report names it.

Baseline file: JSON list of migration IDs that existed before the tool was adopted —
they are not judged, only read as the history of the columns that later ones change (ADR-002).

Config file `migrationguard.json`:

```json
{
  "provider": "postgresql",
  "providerVersion": 16,
  "largeTables": ["users", "events"],
  "severity": { "MC0009": "warning" },
  "baseline": "migrationguard.baseline.json"
}
```

With `"provider": "sqlserver"` (or an alias) there is also `"edition"`: `"enterprise"` (Developer and Evaluation belong here) or
`"standard"` (Web and Express, too); in code `DbProvider.SqlServer(2022, SqlServerEdition.Standard)`. A migration does not tell the
edition, so without the key nothing is assumed and the advice covers both. The key with another provider or without one, and any
other value, is a configuration error (exit code 2).

Exit codes: 0 = clean, 1 = violations at Error severity, 2 = tool failure (bad args,
assembly load failure). Console output: plain text with ANSI colors, no heavy UI deps.
Format modeled on compiler diagnostics: `MC0003 error: <migration id>: <message>`.

`--format text|sarif|github|azure|markdown` selects what goes to the output, `text` by default. `github` and `azure` are the text
followed by the commands that make annotations on GitHub Actions and Azure Pipelines; `markdown` is a page for the job summary.
`--report <format>=<file>`, which can be repeated, also writes files from the same run. A file from an earlier run is removed before the
analysis, and none is written when the run ends with exit code 2. It cannot be combined with `--write-baseline`. Names from the
analyzed assembly and from the repository are written so that neither platform takes them for a command, and Markdown shows them as
text; the platform is not detected.

`--baseline-ref <ref>` skips the migrations that a git ref has (ADR-004). `--release-ref <ref>` names the version that runs on the
database: MC0001 and MC0002 compare the object with it, and its migrations are skipped (ADR-007). Both can be given. An empty value, a
ref that names no commit, no git, or `--write-baseline` next to one of them is exit code 2. When the release cannot be compared,
the findings stay as they are without it, and a note gives the reason.

Operations on objects the release does not use are not findings. Each report lists them under
`Checked against release <ref> (<sha>)`, followed by what was not checked; in SARIF they are `note` notifications. In code this is
`AnalysisResult.Release`, and `Diagnostic.Release` has the verdict of a finding.

`o.ReleaseRef` is the same comparison in the test package. The repository is the one around the output directory of the test. Null
compares with nothing; where the CLI ends with exit code 2, it throws, and it cannot be combined with `WriteBaseline`. `Assert` also
throws when a finding is a Warning only because of the comparison (`ReleaseVerdict.Unconfirmed`), unless the severity of its rule was
set below Error. `o.Report` receives the text report of every `Assert` and `Analyze`. The package depends on exactly its own version
of `MigrationGuard.Core`.

Every report over at least one operation states its coverage, also when there are no findings:
`Coverage: rules ran on <N> of <M> operations; <K> raw SQL operation(s) were not analyzed.` — M is the number of
`Up` operations in the analyzed migrations, K the raw SQL as MC0010 defines it, N = M − K; the part after the
semicolon is left out when K is 0. SARIF carries it as a `note` notification.

A finding with a known location has an `at: <file>:<line>` line. `MigrationCheck` prints the path as compiled, the
CLI maps it onto the repository it runs in. In SARIF the location is the `physicalLocation` GitHub code scanning
requires; when findings have none, the file and stderr carry a warning and the exit code does not change. Findings
acknowledged with `[SafeToRun]` are `note` notifications in SARIF, not results (ADR-005).

## 5. Rule catalog (v1)

Severity defaults in parentheses. **Every rule is provider-aware** — a rule that does
not apply to the configured provider stays silent.

### Rolling-deploy safety
- **MC0001** (Error) `DropColumnOperation` / `DropTableOperation` — old app instances
  still reference the column/table during a rolling deploy. Safe path: expand → migrate
  → contract across two releases. A required column that stays behind needs a default in the
  database, or the new version cannot insert rows.
  With a release to compare with (ADR-007): Error when its model maps the object, when no model ever did, or when the
  comparison is not possible; Warning when only its sources or the raw SQL of its migrations mention the name, or not all of
  that could be searched, whatever severity is configured above that; no finding when nothing does. The same holds for MC0002 and the old name.
- **MC0002** (Error) `RenameColumnOperation` / `RenameTableOperation` — a rename is
  drop+add from the perspective of the running old version. Safe path: add new column,
  dual-write, backfill, switch reads, drop old (separate release).
- **MC0019** (Error; on MySQL a Warning when inserts fail, because that depends on strict mode; Warning on an unknown provider) — a
  migration takes a required column out of the model and leaves it in the database. As `NOT NULL` without a default it rejects every
  `INSERT` of the new version; made nullable, it stops the old version from reading the new rows. Safe path: `AlterColumn` with a
  default. The rule compares the model before a migration with the ones after it and with the model snapshot, and goes back through the
  operations, baseline included, to the last definition of the column. Silent when the snapshot still maps the column, when a later
  migration drops it, when its table is not mapped any more, and when the database fills it. A model or a migration that cannot be read, and
  raw SQL or an unknown operation that may have changed the column, are a note and not a finding. The CLI and `MigrationCheck` read the
  models; `MigrationAnalyzer` alone has only operations and never reports the rule.

### Locking
- **MC0003** (Error) `CreateIndexOperation`:
  - PostgreSQL: plain `CREATE INDEX` blocks writes for the duration of the build.
    Safe path: `migrationBuilder.Sql("CREATE INDEX CONCURRENTLY ...", suppressTransaction: true)`
    — `CONCURRENTLY` cannot run inside a transaction.
  - SQL Server: recommend `ONLINE = ON`, alone in its transaction (note the edition requirement and error 1712). With the
    `standard` edition configured, recommend a maintenance window, and report an index with `SqlServer:Online` as an Error,
    also on a new table: the migration fails with error 1712. MC0004, MC0005 and MC0015 choose their advice in the same way.
  - Silent when the operation carries the configured provider's own annotation for a non-blocking build
    set to `true` (`Npgsql:CreatedConcurrently`, `SqlServer:Online`). On SQL Server that index is still reported when an
    earlier operation of its transaction locks an existing table, because the lock is held for the whole build (Warning).
  - Silent, like every rule about locks (MC0003–MC0006, MC0011–MC0015, MC0018), for a table created in the same
    migration. Its foreign key to an existing table locks that one for a moment, and MC0008 covers it.
- **MC0004** (Error on PostgreSQL and SQL Server, Warning on MySQL) `AlterColumnOperation` making a column `NOT NULL`:
  full table scan under `ACCESS EXCLUSIVE`. Safe path: `ADD CONSTRAINT ... CHECK (col IS NOT NULL) NOT VALID`
  → `VALIDATE CONSTRAINT` in the next migration (weaker lock) → in the one after it, `SET NOT NULL` (PG 12+ uses the
  valid check to skip the scan) and drop the check. Silent when an earlier migration already made the column `NOT NULL`.
- **MC0005** (Error) `AlterColumnOperation` changing the column type — table rewrite,
  except binary-compatible changes (e.g. widening `varchar` length on PostgreSQL is safe;
  `int` → `bigint` is a rewrite). Encode the known-safe list per provider conservatively. Warning when the rewrite
  depends on something the migration does not say (PostgreSQL `timestamp` ↔ `timestamptz`: the session's time zone).
  A type the migration does not name comes from its target model, or else it is the provider's default, where all measured
  packages agree on it.
  SQL Server documents no list of free changes, so a class of changes (both types and the direction of length, precision and
  scale) is an Error only when the lab measured it, and a Warning otherwise.
- **MC0006** (Error) `AddForeignKeyOperation` — validation of existing
  rows under lock. Safe path: `NOT VALID`, then `VALIDATE CONSTRAINT` in the next migration.
  An advice that needs its own transaction (PostgreSQL: MC0004, MC0006, MC0012; SQL Server: MC0003, MC0004, MC0005, MC0015) also names `suppressTransaction: true` when the
  migrations were compiled against EF Core 9, which runs all pending ones in one transaction, or the version is unknown.
- **MC0011** (Warning; Error on SQL Server without the features of Enterprise) `AddColumnOperation` with `NOT NULL` + default on a large table —
  safe on PostgreSQL 11+ (non-volatile default, metadata-only), a rewrite before that. Default expressions are
  compared as a whole with two closed lists, evaluated once and volatile; anything else "may rewrite".
  On SQL Server it depends on the edition: silent only for `enterprise` from 2012, a runtime constant (closed list) and a type of
  limited size (closed list); without a configured edition it reports.

### Long transactions
- **MC0007** (Warning) `UpdateDataOperation` / `DeleteDataOperation` / `SqlOperation`
  containing `UPDATE`/`DELETE` mixed with schema changes in one migration — long
  transaction holding schema locks. Safe path: separate, batched, out-of-band data migration.
  "One migration" means one transaction: a statement outside of it splits the migration, and on EF Core 9 with
  `--baseline-ref` it spans the pending migrations, which the message then names. Only a schema change that comes before the
  data change counts. MySQL commits at every schema change, so there the message is about a migration that fails half-way.
- **MC0008** (Info) No `lock_timeout` set in a migration touching a large table
  (PostgreSQL: recommend `SET lock_timeout = '5s'` as first op; document the SQL Server
  equivalent `SET LOCK_TIMEOUT`).

### Reversibility & analyzability
- **MC0009** (Warning; Info when it depends on raw SQL) `Down()` destroys data relative to `Up()` (e.g. Up adds a column,
  Down drops it — acceptable but flag when Up ran a data backfill of that column or table).
- **MC0010** (Info) Raw `SqlOperation` the tool cannot analyze — emit a notice so the
  human knows this migration was not fully checked. Do NOT attempt SQL parsing;
  a case-insensitive scan for `CREATE INDEX` without `CONCURRENTLY` (PostgreSQL) or `ONLINE = ON` (SQL Server) inside
  SqlOperation text is allowed as a best-effort hint (Info only).

### Rule facts policy — IMPORTANT
A fact about a database may be encoded when official documentation states it **or** the lock lab measured it
(`tests/MigrationGuard.LockLab`, results in `docs/evidence/lock-matrix.md`). When they disagree, the rule describes the
measurement and its page names both sources. What each severity has to prove: ADR-006.

Every rule doc in `docs/rules/MCxxxx.md` must contain: what EF generates, why it hurts,
the safe alternative with a code sample, and **links to official documentation**
(postgresql.org / learn.microsoft.com). **If you can neither cite nor measure a fact,
mark it `> ⚠️ TODO: verify` and set the rule to Warning instead of Error.
Never encode invented database behavior.** A new or changed rule about locks, and every
advice that names a database operation, needs a case in the lab.

## 6. Provider profiles

```csharp
public abstract class ProviderProfile
{
    public abstract bool IndexCreationBlocksWrites { get; }
    public abstract bool SetNotNullRequiresScan(int version);
    public abstract bool AddNotNullColumnWithDefaultIsMetadataOnly(int version);
    // ... grow as rules need
}
// Implementations: PostgreSqlProfile(version), SqlServerProfile(version)
// Unknown provider => run only provider-agnostic rules (MC0001, MC0002, MC0007, MC0009, MC0010, MC0017, MC0019)
```

## 7. Phases — work strictly in this order

### Phase 0 — SPIKE (do this first, throwaway code allowed)
**Goal: prove the ALC loading path works.** In a scratch console project:
1. Create a minimal EF Core app with 2 migrations (PostgreSQL provider), build it.
2. From a separate process, load its DLL with `AssemblyLoadContext` +
   `AssemblyDependencyResolver` (pointed at the target's `.deps.json`).
3. Find `Migration` subclasses, instantiate, set `ActiveProvider`, read `UpOperations`,
   print operation types.
4. Document findings (EF version mismatches between host and target? shared framework
   issues?) in `docs/adr/ADR-002-assembly-loading.md`.

**Gate:** if this proves fragile, the Tool ships later and `MigrationGuard.Testing`
becomes the only v1 entry point. The rest of the spec is unchanged — the Core engine
is identical in both modes. Do not proceed to Phase 1 until this decision is written down.

### Phase 1 — Core engine + 3 rules
- `MigrationGuard.Core`: rule engine, `Diagnostic`, `AnalysisContext`, provider profiles
  (PostgreSQL only for now), config loading.
- Rules: MC0001, MC0002, MC0003.
- `MigrationGuard.Annotations` with `[SafeToRun]`, honored by the engine.
- Unit tests: build `MigrationOperation` lists by hand, assert diagnostics. Aim for
  every rule having: triggering case, non-triggering case, suppressed-by-SafeToRun case.
- ADR-001 (why semantic model, not Roslyn / SQL parsing).

### Phase 2 — Testing package + fixtures
- `MigrationGuard.Testing` with `MigrationGuard.Assert<TContext>()` — resolves the
  migrations assembly from the context's assembly, runs the engine, throws an
  exception whose message is the full formatted report.
- `MigrationGuard.Fixtures`: real DbContext, real `dotnet ef` generated migrations —
  at least one violating each Phase 1 rule and several clean ones.
- End-to-end test: `Assert<FixturesContext>()` reports exactly the expected diagnostics.
- Baseline file support.

### Phase 3 — Remaining rules + docs
- MC0004–MC0011, SQL Server profile.
- `docs/rules/*.md` for every rule (see facts policy).
- Config file: severity overrides, largeTables.

### Phase 4 — CLI tool + CI
- `MigrationGuard.Tool` using the Phase 0 loading approach (if the gate passed).
- `System.CommandLine`: `--assembly`, `--context`, `--config`, `--format text|sarif`.
- SARIF output (drives GitHub PR annotations).
- GitHub Actions workflow: build, test, pack; `dotnet pack` produces all 4 packages.

## 8. Working agreements

- Initialize git at the start. **Commit at least once per phase**, conventional commits
  (`feat:`, `test:`, `docs:`, `chore:`).
- `dotnet build` and `dotnet test` must pass before every commit.
- TreatWarningsAsErrors everywhere.
- No dependencies beyond: EF Core Relational (Core), System.CommandLine (Tool),
  xUnit + FluentAssertions-free asserts (tests; use plain xUnit `Assert` —
  FluentAssertions is commercially licensed now). Exception: Testcontainers, in the lock lab only
  (`tests/MigrationGuard.LockLab`), which is neither packed nor needed by `dotnet test`.
- Keep the engine synchronous — there is no I/O in analysis. Models and sources of a release are read before it.
- Do not implement SQL parsing anywhere. Raw-SQL checks look at the start of a statement, using the one
  shared scan that splits on `;` outside literals and comments (MC0007, MC0009, and MC0010 for the
  statements the tool itself recommends; those with `ONLINE = ON` are closed forms matched as a whole, because T-SQL needs
  no `;`); MC0010's `CREATE INDEX` hint is a `Contains` check, max. MC0009 also looks
  for a known table or column name as a whole word, only to rule a finding out. The release context does the same in the raw
  SQL and the sources of the release, only to find a doubt: a match turns silence into a Warning, never the other way round.
- README last (Phase 4), but keep a running `docs/NOTES.md` with decisions as you go.
- If NuGet.org is reachable, check that the `MigrationGuard` package ID is free
  (`dotnet package search MigrationGuard --exact-match`); if taken or unreachable,
  proceed with the name anyway and note it in NOTES.md — renaming is a find/replace later.

## 9. Definition of done (v1)

1. `MigrationGuard.Assert<FixturesContext>()` fails the fixture test suite with
   exactly the expected diagnostics, and passes after adding `[SafeToRun]` / baseline.
2. All rules MC0001–MC0011 implemented, each with unit tests and a docs page.
3. ADR-001 and ADR-002 written.
4. CI green; `dotnet pack` produces 4 packages with SourceLink and deterministic build.
5. The tool (if Phase 0 gate passed) analyzes the Fixtures assembly from the command
   line and returns exit code 1 with readable output.
