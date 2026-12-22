# MigrationGuard

**Catch dangerous EF Core migrations before they reach production.** MigrationGuard reads your
migrations and fails the build when one contains an operation that is risky on a live database.

```
20260716160227_DropCustomerBio
  MC0001 error: Drops column "Bio" from "Customers". During a rolling deploy, old app instances still read/write this column.
      at: tests/MigrationGuard.Fixtures/Migrations/20260716160227_DropCustomerBio.cs:13
      safe: Expand → migrate → contract: stop using the column and deploy first, then drop it in a later migration. For the first step remove the property, delete only DropColumn from the generated migration, and if the column is NOT NULL without a default in the database, add one there with AlterColumn: otherwise every INSERT of the new version fails.
      docs: https://github.com/Mefju08/Migration-Guard/blob/v0.6.0/docs/rules/MC0001.md
```

It catches four families of problem:

- **Rolling-deploy breakage** — dropping or renaming a column while the previous app version is still serving traffic.
- **Long locks** — a plain `CREATE INDEX`, `SET NOT NULL`, or a new constraint blocking reads/writes while it scans.
- **Table rewrites** — changing a column type, or adding a stored generated / identity column.
- **Irreversible data loss** — a `Down` that throws away what `Up` backfilled.

It is a .NET counterpart of Ruby's [`strong_migrations`](https://github.com/ankane/strong_migrations).

---

## Quick start

**1. Install** into your existing test project:

```bash
dotnet add package MigrationGuard.Testing
```

**2. Add one test:**

```csharp
using MigrationGuard.Core;
using MigrationGuard.Testing;

public class MigrationSafetyTests
{
    [Fact]
    public void Migrations_are_production_safe() =>
        MigrationCheck.Assert<AppDbContext>(o => o.Provider = DbProvider.PostgreSql(version: 16));
}
```

**3. Run it.** The test fails with the full report as its message:

```
MigrationGuard found 23 issues in 17 of 24 migrations:

20260716160205_CreateCustomerEmailIndex
  MC0003 error: Creates index "IX_Customers_Email" on "Customers". On PostgreSQL a plain index build holds table locks for the duration of the build.
      at: /src/tests/MigrationGuard.Fixtures/Migrations/20260716160205_CreateCustomerEmailIndex.cs:13
      safe: Build the index without holding a write lock: configure it with IsCreatedConcurrently() in the model, or use migrationBuilder.Sql("CREATE INDEX CONCURRENTLY ...", suppressTransaction: true). …
      docs: https://github.com/Mefju08/Migration-Guard/blob/v0.6.0/docs/rules/MC0003.md

20260716160227_DropCustomerBio
  MC0001 error: Drops column "Bio" from "Customers". During a rolling deploy, old app instances still read/write this column.
      at: /src/tests/MigrationGuard.Fixtures/Migrations/20260716160227_DropCustomerBio.cs:13
      safe: Expand → migrate → contract: stop using the column and deploy first, then drop it in a later migration. …
      docs: https://github.com/Mefju08/Migration-Guard/blob/v0.6.0/docs/rules/MC0001.md

…

Summary: 17 error(s), 4 warning(s), 2 info, 2 acknowledged.
Coverage: rules ran on 31 of 32 operations; 1 raw SQL operation(s) were not analyzed.
…
note: a reviewed-and-accepted operation can be acknowledged with [SafeToRun("MC0003", "why it is safe here")] on the migration class.
```

*(abridged — output from this repo's fixture migrations, with the checkout folder shortened to `/src`)*

No database is involved. MigrationGuard reads EF Core's own operation model, so the test is as fast as
any unit test and runs anywhere. What the `at:` and `Coverage:` lines say is explained in
[Reading the report](#reading-the-report).

> **Why `MigrationCheck` and not `MigrationGuard`?** A type named `MigrationGuard` cannot coexist with
> the library's `MigrationGuard.*` namespaces — the compiler rejects it with `CS0434`. See
> [ADR-003](https://github.com/Mefju08/Migration-Guard/blob/master/docs/adr/ADR-003-entry-point-naming.md).

---

## A check fired. Now what?

You have four options, roughly in order of preference.

### 1. Fix it — follow the `safe:` line

Every diagnostic carries the safe alternative for that exact operation, and the `docs:` link explains
what the database does and why. For MC0003 on PostgreSQL, let Npgsql build the index without blocking writes:

```csharp
// in OnModelCreating; the next migration then gets .Annotation("Npgsql:CreatedConcurrently", true)
modelBuilder.Entity<Customer>().HasIndex(c => c.Email).IsCreatedConcurrently();
```

MC0003 recognizes that annotation and stays silent. On SQL Server the counterpart is `IsCreatedOnline()`, which
needs an edition with online index operations. You can also write the statement yourself:

```csharp
// instead of migrationBuilder.CreateIndex(...)
migrationBuilder.Sql(
    "CREATE INDEX CONCURRENTLY \"IX_Customers_Email\" ON \"Customers\" (\"Email\")",
    suppressTransaction: true);
```

> **Do you deploy with `dotnet ef migrations script --idempotent`?** PostgreSQL cannot run either form
> of `CONCURRENTLY` inside such a script, and once the index is concurrent MigrationGuard does not warn about it. Use
> a plain script, `dotnet ef database update` or a migration bundle; see
> [MC0003](https://github.com/Mefju08/Migration-Guard/blob/master/docs/rules/MC0003.md#deploying-a-concurrent-index-with---idempotent).

### 2. Suppress one rule on one migration — `[SafeToRun]`

When you have checked and it genuinely is safe. The reason is required, so the decision stays auditable
in review and in `git blame`:

```csharp
using MigrationGuard.Annotations;

[SafeToRun("MC0003", "table has 200 rows, verified 2026-07-12")]
public partial class AddUserIndex : Migration { }
```

An empty or blank reason suppresses nothing: the finding stays, and a `note:` names the migration and the rule.

> This attribute goes on the migration, so the project that **owns your migrations** needs
> `dotnet add package MigrationGuard.Annotations`. It is netstandard2.0 with zero dependencies — that
> is the whole reason it ships separately from the engine.

### 3. Ignore everything that already shipped — baseline

See [Adopting on an existing project](#adopting-on-an-existing-project) below.

### 4. Tune the rule globally — severity

Downgrade a rule so it reports without failing the build, or turn it off completely:

```csharp
MigrationCheck.Assert<AppDbContext>(o =>
{
    o.Provider = DbProvider.PostgreSql(16);
    o.Severity("MC0009", Severity.Warning);  // report, don't fail
    o.Disable("MC0017");                     // off entirely
});
```

Only **Error** fails the build. `Warning` and `Info` are advisory — to see them, use the CLI or the
non-throwing `MigrationCheck.Analyze<AppDbContext>()`, which returns the `AnalysisResult` instead.

---

## Adopting on an existing project

A repo with existing migrations will light up on the first run — those migrations already shipped, and
rewriting history helps nobody. Baseline them: list their ids in a JSON file and MigrationGuard skips
them entirely, so the tool only judges what you write from now on.

```json
["20240101120000_InitialCreate", "20240115090000_AddOrders"]
```

A migration id is simply its file name without `.cs`. Generate the file with either built-in generator
— no scripting required:

```csharp
// one-off (e.g. in a temporary test) — writes every current migration id, returns the count
MigrationCheck.WriteBaseline<AppDbContext>("migrationguard.baseline.json");
```

```bash
dotnet migration-check --assembly bin/Debug/net10.0/MyApp.dll --context AppDbContext \
    --write-baseline migrationguard.baseline.json
```

Baselined migrations stay visible: the report's summary counts them (`… 12 baselined.`), so a run
that skipped half the history cannot read as a full clean bill of health.

Then point at it, and make sure the file reaches the test's output directory:

```csharp
MigrationCheck.Assert<AppDbContext>(o =>
{
    o.Provider = DbProvider.PostgreSql(16);
    o.Baseline = "migrationguard.baseline.json";
});
```

```xml
<None Update="migrationguard.baseline.json" CopyToOutputDirectory="PreserveNewest" />
```

A relative path is resolved against the working directory first, then against the context assembly's
directory. If it resolves to nothing you get a `FileNotFoundException` — a configuration error, not a
finding.

**In a pull request the CLI needs no file at all.** Point `--baseline-ref` at the target branch and only
the migrations that branch does not have are analyzed:

```bash
dotnet migration-check --assembly bin/Release/net10.0/MyApp.dll --context AppDbContext \
    --baseline-ref origin/main
```

A migration counts as known when its id appears in a `[Migration("…")]` attribute of any `.cs` file on
that ref. Known migrations are reported as baselined, together with those from a baseline file if you
have one, and a `note:` says how many there were and on which commit. Two things to know:

- An old migration *edited* on your branch keeps its id, so it is skipped.
- The flag is for pull requests. On a push to `main`, `origin/main` is the commit being built, so every
  migration is known and nothing is analyzed.

It needs `git` on `PATH` and the ref's history in the checkout; see the
[CI example](#continuous-integration) and [ADR-004](https://github.com/Mefju08/Migration-Guard/blob/master/docs/adr/ADR-004-git-baseline.md).

---

## Reading the report

**`at:` — where the operation is.** The file and line of the statement in `Up` that added the operation, or the first
line of `Up` when the exact statement cannot be determined. Where they come from, and what to do when the line is
missing: [Files and lines](#files-and-lines).

**`Coverage:` — how much was checked.** It counts the `Up` operations of the analyzed migrations and says how many
were raw SQL that MigrationGuard cannot read. "Rules ran on" does not mean "proved safe": only the kinds of operation
in the [rule catalog](#rule-catalog) have a rule. The line stays when you disable or acknowledge MC0010.

**A migration without `Down`** is analyzed like any other. When `Down` is missing or throws an exception itself, only its
`Up` is checked. When `Down` fails for another reason, such as a missing assembly or file, and on every exception from `Up`,
the migration could not be read, and the run fails.

---

## Command-line tool

For pipelines that analyze a **compiled** assembly rather than running your test suite:

```bash
dotnet tool install --global MigrationGuard.Tool

dotnet migration-check \
    --assembly src/MyApp/bin/Release/net10.0/MyApp.dll \
    --context AppDbContext \
    --config migrationguard.json
```

| Option | Required | Meaning |
|---|---|---|
| `--assembly` | yes | Path to the compiled assembly containing the migrations |
| `--context` | yes | DbContext name — simple (`AppDbContext`) or full |
| `--config` | no | Path to `migrationguard.json`; without it the provider is auto-detected from the assembly's references (a default version is assumed — a `note:` says so), falling back to provider-agnostic rules only |
| `--format` | no | `text` (default) or `sarif` |
| `--write-baseline` | no | Write every discovered migration id to this file and exit — adoption in an existing project |
| `--baseline-ref` | no | Skip migrations already present on this git ref, e.g. `origin/main`. Runs `git` in the current directory, so run the tool inside the repository, with the ref fetched (`fetch-depth: 0` in GitHub Actions). Cannot be combined with `--write-baseline` |

The report is the same as in the [quick start](#quick-start), with paths relative to the repository.
`[SafeToRun]` acknowledgements stay visible for audit:

```
…

acknowledged by [SafeToRun] (2):
  MC0003 20260716160326_CreateOrderTotalIndexSafe — Orders is small in this fixture; a blocking index build is acceptable here.
  …

Summary: 17 error(s), 4 warning(s), 2 info, 0 not analyzed, 2 acknowledged.
Coverage: rules ran on 31 of 32 operations; 1 raw SQL operation(s) were not analyzed.
note: [SafeToRun] for MC0001 on 20261221224140_DropOrderPayloadBlankReason has no reason, so it suppresses nothing — say why the operation is safe, or remove the attribute.
…
```

Docs links point at this build's own version tag, so they stay valid even after files move on `master`.
When you don't configure a provider, MigrationGuard auto-detects it from the assembly's references and
says so in a `note:` (with the assumed version to pin); if it can't — ambiguous or no provider
reference — the report notes that provider-specific rules are inactive, so silence never reads as a
clean bill of health.

**Exit codes:** `0` clean · `1` violations at Error severity · `2` tool failure — bad arguments, the
assembly or context could not be loaded, the `--baseline-ref` could not be read, or a migration could not
be analyzed. Exit 2 is deliberate:
an unanalyzable migration must never be reported as clean ([ADR-002](https://github.com/Mefju08/Migration-Guard/blob/master/docs/adr/ADR-002-assembly-loading.md)).

**The tool runs the code of your migrations.** Do not point it at an assembly you do not trust, such as one built from
a stranger's pull request in a job that has secrets
([security policy](https://github.com/Mefju08/Migration-Guard/blob/master/SECURITY.md)).

**Point `--assembly` at the application's build output** (the startup project's `bin/`, or `dotnet
publish` output) — the tool resolves your EF provider and other dependencies from that directory.
The most common mistake is pointing at the migrations *class library's* own `bin/`: a class
library's build output has no NuGet dependencies in it, so the run fails with
`Could not load file or assembly '<some dependency>'`. Either aim at the app's output (the
migrations dll is copied there too), or make the class library self-contained by adding
`<CopyLocalLockFileAssemblies>true</CopyLocalLockFileAssemblies>` to its `.csproj`. The tool
detects this case and prints the same guidance as a `hint:` line.

**The tool runs on the newest .NET runtime installed on the machine**, so it can load an assembly built
for any runtime you have. If the target needs a runtime that is not installed, the run ends with exit 2
and a `hint:` to install it — never as clean.

**An assembly that uses ASP.NET Core**, such as a web project with its migrations inside, needs the ASP.NET Core Runtime on
the machine. The .NET SDK and the `aspnet` container images have it, the `runtime` images do not. The tool notices and runs
itself again with ASP.NET Core. Other assemblies need only the .NET runtime.

---

## Continuous integration

**Fail the pull request:**

```yaml
- run: dotnet test              # if you use the Testing package, you are already done
```

**Or run the CLI and get PR annotations on the migration's own line via SARIF:**

```yaml
jobs:
  migration-safety:
    runs-on: ubuntu-latest
    permissions:
      contents: read
      security-events: write        # required to upload SARIF
    steps:
      - uses: actions/checkout@v4
      - uses: actions/setup-dotnet@v4
        with:
          dotnet-version: 10.0.x

      - run: dotnet build src/MyApp/MyApp.csproj -c Release
      - run: dotnet tool install --global MigrationGuard.Tool

      - name: Analyze migrations
        id: check
        continue-on-error: true     # let the upload run, then fail explicitly below
        run: |
          dotnet migration-check \
            --assembly src/MyApp/bin/Release/net10.0/MyApp.dll \
            --context AppDbContext \
            --config migrationguard.json \
            --format sarif > migrationguard.sarif

      - uses: github/codeql-action/upload-sarif@v4
        with:
          sarif_file: migrationguard.sarif

      - name: Fail on violations
        if: steps.check.outcome == 'failure'
        run: exit 1
```

**To judge only the migrations a pull request adds**, fetch the full history and pass the target branch:

```yaml
      - uses: actions/checkout@v4
        with:
          fetch-depth: 0            # the default checkout has a single commit and no origin/<base>

      # … build and install the tool as above …

      - name: Analyze new migrations
        if: github.event_name == 'pull_request'
        env:
          BASE_REF: ${{ github.base_ref }}   # through env, not inline in run: — it is untrusted input
        run: |
          dotnet migration-check \
            --assembly src/MyApp/bin/Release/net10.0/MyApp.dll \
            --context AppDbContext \
            --config migrationguard.json \
            --baseline-ref "origin/$BASE_REF"
```

SARIF maps `Error → error`, `Warning → warning`, `Info → note`. Each result points at the file and line of the
operation and links back to that rule's documentation page. `[SafeToRun]` acknowledgements, the coverage line and
notes are in the file as notifications, so they open no alerts.

GitHub shows a finding in the pull request when its line is part of the diff, and rejects the whole file if a
result has no source file. The tool prints a `warning:` in that case; [Files and lines](#files-and-lines) says how to
fix it. A pull request from a fork gets a read-only token and cannot upload.

A **tool failure** (exit 2) writes the reason to stderr. If the assembly, the context or an option was the problem,
there is no SARIF, so check the step log when the upload has nothing to read. If a migration could not be analyzed,
the file has the findings of the others and the reason as a notification.

### Files and lines

Files and lines come from the debug symbols (PDB) of the assembly with your migrations, not from the source code.
Portable symbols are the .NET SDK default, so usually there is nothing to set up. They never affect what is found
or the exit code.

- **No `at:` lines?** The symbols are missing or do not match the assembly. Build with `DebugType` `portable` and
  keep the `.pdb` next to the `.dll`, or set `DebugType` to `embedded`.
- **The CLI prints paths relative to the repository**, which is the nearest folder with `.git` at or above the
  current directory (without one, the current directory). For an assembly built elsewhere, such as on a CI agent or
  with deterministic `/_/…` paths, it drops leading folders from the recorded path until the rest exists in the
  repository.
- **Built in a container?** Keep the repository's folder layout there. `/app/src/App/Migrations/X.cs` matches
  `src/App/Migrations/X.cs`, but if only the contents of `src` were copied, `/app/App/Migrations/X.cs` matches
  nothing. Such a finding keeps the recorded path, and a `note:` says so.
- **Paths of the build machine can show up in the report and in SARIF** when a file cannot be matched. Keep that in
  mind if you publish either of them.
- **`MigrationCheck` prints the path as the compiler recorded it**, so an IDE can open it after a local build.

---

## Configuration

Everything is available both in code and in `migrationguard.json`:

```json
{
  "provider": "postgresql",
  "providerVersion": 16,
  "largeTables": ["users", "events"],
  "severity": { "MC0009": "warning", "MC0017": "none" },
  "baseline": "migrationguard.baseline.json"
}
```

| Key | Code equivalent | Notes |
|---|---|---|
| `provider` | `o.Provider = DbProvider.PostgreSql(16)` | `postgresql` \| `sqlserver` \| `mysql`; anything else = unknown provider |
| `providerVersion` | argument to `DbProvider.*` | Drives version-dependent rules; defaults to 16 / 2022 / 8 |
| `edition` | `DbProvider.SqlServer(2022, SqlServerEdition.Standard)` | SQL Server only: `enterprise` \| `standard`; decides whether [online operations](https://github.com/Mefju08/Migration-Guard/blob/master/docs/rules/MC0003.md#the-edition-sql-server) are advised or reported |
| `largeTables` | `o.LargeTables = ["users"]` | Enables MC0008 and MC0011, which only matter at size |
| `severity` | `o.Severity(id, Severity.Warning)` | `error` \| `warning` \| `info` \| `none` |
| — | `o.AddRule(new NoTruncateRule())` | [Your own rule](#writing-your-own-rule), next to the built-in ones |
| `baseline` | `o.Baseline = "..."` | JSON array of migration ids to skip |
| — | `o.MigrationsAssembly = typeof(SomeMigration).Assembly` | When migrations live outside the context's assembly (`MigrationsAssembly(...)`) |
| — | `o.AllowNoMigrations = true` | Permit a run that finds zero migrations (default: that throws — see below) |

**Zero migrations found = error, not "clean".** With migrations generated into a separate project,
the default lookup (the context's own assembly) finds nothing — and a green test that analyzed
nothing would be a false sense of safety. Both the Testing package and the CLI fail loudly in that
case; set `o.MigrationsAssembly` to point at the right assembly, or `o.AllowNoMigrations = true` for
a project that genuinely has no migrations yet.

`none` disables a rule completely — the same convention `.editorconfig` uses for diagnostics; in code
that is `o.Disable("MC0017")`.

**`largeTables` matters.** Two rules stay silent until you declare which tables are big, because on a
small table their operations are harmless: MC0011 (adding a NOT NULL column with a default) and MC0008
(no `lock_timeout`). List the tables where a full rewrite or a lock queue would actually hurt.

---

## Rule catalog

| Rule | Default severity | What it catches |
|------|------------------|-----------------|
| [MC0001](https://github.com/Mefju08/Migration-Guard/blob/master/docs/rules/MC0001.md) | Error | Dropping a column/table (breaks old instances during rolling deploy) |
| [MC0002](https://github.com/Mefju08/Migration-Guard/blob/master/docs/rules/MC0002.md) | Error | Renaming a column/table (drop+add for the running old version) |
| [MC0003](https://github.com/Mefju08/Migration-Guard/blob/master/docs/rules/MC0003.md) | Error (PG) / Warning (SQL Server) | Creating an index (blocking build; silent on MySQL — online) |
| [MC0004](https://github.com/Mefju08/Migration-Guard/blob/master/docs/rules/MC0004.md) | Error (PG) / Warning (SQL Server, MySQL) | Making a column NOT NULL (blocking scan / Sch-M lock / in-place rebuild) |
| [MC0005](https://github.com/Mefju08/Migration-Guard/blob/master/docs/rules/MC0005.md) | Error (PG, SQL Server, MySQL) | Changing a column type (table rewrite) |
| [MC0006](https://github.com/Mefju08/Migration-Guard/blob/master/docs/rules/MC0006.md) | Warning | Adding a foreign key (validation under lock) |
| [MC0007](https://github.com/Mefju08/Migration-Guard/blob/master/docs/rules/MC0007.md) | Warning | Data change (UPDATE/DELETE) inside a migration |
| [MC0008](https://github.com/Mefju08/Migration-Guard/blob/master/docs/rules/MC0008.md) | Info | No `lock_timeout` on a large table |
| [MC0009](https://github.com/Mefju08/Migration-Guard/blob/master/docs/rules/MC0009.md) | Warning | `Down` would destroy data that `Up` backfilled |
| [MC0010](https://github.com/Mefju08/Migration-Guard/blob/master/docs/rules/MC0010.md) | Info | Raw SQL that cannot be analyzed |
| [MC0011](https://github.com/Mefju08/Migration-Guard/blob/master/docs/rules/MC0011.md) | Warning | Adding a NOT NULL column with a default to a large table |
| [MC0012](https://github.com/Mefju08/Migration-Guard/blob/master/docs/rules/MC0012.md) | Error | Adding a check constraint (validation under lock) |
| [MC0013](https://github.com/Mefju08/Migration-Guard/blob/master/docs/rules/MC0013.md) | Error (PG, SQL Server, MySQL) | Adding a stored generated column (table rewrite) |
| [MC0014](https://github.com/Mefju08/Migration-Guard/blob/master/docs/rules/MC0014.md) | Error (PG, SQL Server, MySQL) | Adding an identity/auto-incrementing column (table rewrite) |
| [MC0015](https://github.com/Mefju08/Migration-Guard/blob/master/docs/rules/MC0015.md) | Error (PG, SQL Server) | Adding a unique constraint (index build under the strongest lock) |
| [MC0016](https://github.com/Mefju08/Migration-Guard/blob/master/docs/rules/MC0016.md) | Warning (PG) | Adding a `json` column (docs recommend `jsonb`) |
| [MC0017](https://github.com/Mefju08/Migration-Guard/blob/master/docs/rules/MC0017.md) | Info | Non-unique index over more than three columns |
| [MC0018](https://github.com/Mefju08/Migration-Guard/blob/master/docs/rules/MC0018.md) | Error (PG) | Dropping an index (ACCESS EXCLUSIVE; also fires on the implicit drop when EF replaces an index) |

Each rule's page states what EF generates, why it hurts, the safe alternative with code, and links to
the official documentation the behavior came from.

### Providers

- **PostgreSQL** — fully modeled (all 18 rules).
- **SQL Server** — modeled from Microsoft's documentation and our own measurements: the Sch-M lock taken by ALTER TABLE,
  WITH CHECK validation of new constraints (safe path: `WITH NOCHECK` + re-check), `ONLINE = ON`
  (2016+; MC0003 is silent for an index created with `IsCreatedOnline()`, unless an earlier operation of its
  transaction keeps a lock), and the 2012+/Enterprise metadata-only fast path for constant defaults. What the
  documentation leaves out was measured on 2017 to 2025: MC0005, MC0013, MC0014 and MC0015 rest on the
  [lock matrix](https://github.com/Mefju08/Migration-Guard/blob/master/docs/evidence/lock-matrix.md).
  MC0016 and MC0018 stay silent.
- **MySQL** — modeled from the verified MySQL 8.4 *InnoDB Online DDL Operations* reference. MySQL is
  unusually online, so several rules deliberately stay **silent**: creating/dropping an index (MC0003,
  MC0018) permits concurrent DML, and adding a column is instant (MC0011). What fires: MC0005 (a type
  change is COPY-only; the one no-rewrite case is an in-place VARCHAR widening within the same
  length-byte class), MC0004 (Warning — in-place rebuild, writes continue), MC0006 (COPY under
  `foreign_key_checks`), MC0013/MC0014 (stored generated / auto-increment rebuild the table). MC0012 and
  MC0015 stay silent (no verified fact). **MariaDB is not covered** — its online-DDL behavior differs and
  is not verified; a `mariadb` provider resolves to unknown.
- **Unknown / other** — only provider-agnostic rules (MC0001, MC0002, MC0007, MC0009, MC0010, MC0017) run.

**Auto-detection.** If you don't set a provider, MigrationGuard detects it from the assemblies your
migrations reference (Npgsql → PostgreSQL, `Microsoft.EntityFrameworkCore.SqlServer` → SQL Server,
Pomelo → MySQL) and assumes a default version, saying so in a `note:`. The server version can't be
detected, so pin it explicitly (`o.Provider = DbProvider.PostgreSql(17)` or `"provider"` in
`migrationguard.json`) to drive version-dependent rules. Detection deliberately does nothing when the
references are ambiguous (more than one provider) or when you set `DbProvider.Unknown()` on purpose.

**MigrationGuard never claims something is safe on an unverified fact.** Where a database behavior could
not be confirmed from official documentation it is marked `⚠️ TODO` in the rule page and the rule stays
at Warning rather than Error. All three providers are covered end-to-end by real `dotnet ef`-generated
fixture migrations.

---

## Writing your own rule

A rule implements `IMigrationRule` — a pure function from a migration's operations to diagnostics:

```csharp
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using MigrationGuard.Core;

public sealed class NoTruncateRule : IMigrationRule
{
    public string Id => "APP0001";

    public IEnumerable<Diagnostic> Analyze(MigrationInfo migration, AnalysisContext ctx)
    {
        foreach (MigrationOperation op in migration.UpOperations)
        {
            if (op is SqlOperation sql && sql.Sql.Contains("TRUNCATE", StringComparison.OrdinalIgnoreCase))
                yield return new Diagnostic(
                    Id, Severity.Error, migration.Id,
                    "TRUNCATE in a migration empties the table with no way back.",
                    "Delete in batches from a maintenance job instead.",
                    Location: migration.LocationOf(op));
        }
    }
}
```

`Location` gives the finding its `at:` line. If a rule leaves it out, the finding points at the first line of `Up`.

Add the rule to the built-in set (`AddRule` needs `MigrationGuard.Testing` 0.5.0 or later, `LocationOf` 0.6.0):

```csharp
MigrationCheck.Assert<AppDbContext>(o =>
{
    o.Provider = DbProvider.PostgreSql(16);
    o.AddRule(new NoTruncateRule());
    o.Severity("APP0001", Severity.Warning);  // optional; AddRule must come first
});
```

`[SafeToRun("APP0001", "…")]` and severity overrides work on your rules exactly as on the built-in ones —
the engine keys both off the rule id. Ids must be unique, and `MC` followed by four digits is reserved for
built-in rules, present and future, so pick a prefix of your own.

The CLI runs only the built-in rules. To analyze without `MigrationCheck`, compose the engine directly —
every piece of it is public API:

```csharp
ProviderProfile provider = DbProvider.PostgreSql(16);

IReadOnlyList<MigrationInfo> migrations = MigrationLoader.Load(
    typeof(AppDbContext).Assembly, typeof(AppDbContext), provider.ActiveProvider);

var analyzer = new MigrationAnalyzer([.. MigrationAnalyzer.DefaultRules(), new NoTruncateRule()]);
AnalysisResult result = analyzer.Analyze(migrations, new AnalysisContext(provider));

Assert.False(result.HasErrors, DiagnosticFormatter.FormatReport(result));
```

Pass the whole `result`, not only `result.Diagnostics`: the coverage line, acknowledgements and notes come from it.

---

## How it works

MigrationGuard analyzes the **EF Core semantic model** — the same operation list EF itself turns into SQL. Not
source code, not SQL text. In short:

```csharp
var migration = (Migration)Activator.CreateInstance(migrationType)!;
migration.ActiveProvider = "Npgsql.EntityFrameworkCore.PostgreSQL";
IReadOnlyList<MigrationOperation> ops = migration.UpOperations;   // ← rules pattern-match on these
```

Reading the operations means running `Up`. The loader passes it a `MigrationBuilder` of its own, which also notes the
statement that added each operation; the debug symbols turn that into a file and a line.

No Roslyn, no SQL parsing, no database connection. The rationale, and what that buys and costs, is in
[ADR-001](https://github.com/Mefju08/Migration-Guard/blob/master/docs/adr/ADR-001-analysis-layer.md); the CLI's isolated assembly loading is in
[ADR-002](https://github.com/Mefju08/Migration-Guard/blob/master/docs/adr/ADR-002-assembly-loading.md), and the files and lines are in
[ADR-005](https://github.com/Mefju08/Migration-Guard/blob/master/docs/adr/ADR-005-source-locations.md).

The one thing it cannot read is raw `migrationBuilder.Sql(...)` — that is reported as MC0010, once per
migration, so you know it was not fully checked rather than silently passed. A few statements the tool itself
recommends (`SET lock_timeout`, `CREATE`/`DROP INDEX CONCURRENTLY`) are recognized and not reported; the
[rule page](https://github.com/Mefju08/Migration-Guard/blob/master/docs/rules/MC0010.md) has the exact list.

## Parity with strong_migrations

Benchmarked against [`strong_migrations`](https://github.com/ankane/strong_migrations)' 24 checks. Three
cannot apply to EF Core (`force: true` is an ActiveRecord concept; exclusion constraints and enum renames
have no EF operation — they surface as raw SQL via MC0010). Of the 18 provider-neutral checks that do
apply, **17 are fully covered and one partially**: *renaming a schema* is caught only when it arrives as
a `RenameTable` with a new schema, because a standalone schema rename has no EF Core operation. The 3
MySQL/MariaDB-specific checks have not yet been individually re-benchmarked against the new MySQL profile
(which is modeled from the MySQL 8.4 InnoDB Online DDL reference, not from strong_migrations' list).

Feature parity: `safety_assured` → `[SafeToRun]` · `start_after` → baseline · `target_version` →
`providerVersion` · custom checks → `o.AddRule(...)` · disabling a check → `o.Disable("MC0017")`.

Deliberately **out of scope**: strong_migrations' "safe by default" auto-rewriting and its lock/statement
timeout and retry settings — those belong to a migration *runner*. MigrationGuard is an analyzer: MC0008
advises on `lock_timeout`, it does not execute anything.

## Packages

| Package | Install it in | Purpose |
|---------|---------------|---------|
| `MigrationGuard.Testing` | your test project | `MigrationCheck.Assert<TContext>()` |
| `MigrationGuard.Annotations` | the project owning your migrations | `[SafeToRun]` (netstandard2.0, zero deps) |
| `MigrationGuard.Tool` | global tool | `dotnet migration-check` |
| `MigrationGuard.Core` | — | Engine, rules, provider profiles; comes with the others |

## Compatibility

.NET 8, 9, 10 and 11 with EF Core 8 through 11. `MigrationGuard.Testing` and `MigrationGuard.Core`
target `net8.0` and need EF Core 8.0.10 or later; your project's newer EF Core is used as-is.
`MigrationGuard.Tool` ships `net8.0`, `net10.0` and `net11.0` builds and runs on the newest installed
runtime. The repository's tests exercise EF Core 8, 10 and 11.

## Versioning and support

MigrationGuard follows [Semantic Versioning](https://semver.org). All four packages always share one version number,
so update them together.

- **Before 1.0 a minor version can contain breaking changes.** Its
  [release notes](https://github.com/Mefju08/Migration-Guard/releases) list every one of them. A patch version
  contains none.
- **A new rule, or a rule raised to a higher severity, comes only in a minor version**, because it can fail your
  build. A patch can remove a false positive.
- **Supported .NET and EF Core versions** are those under [Compatibility](#compatibility). One is dropped only in a
  minor version, and the release notes announce it.
- **Security:** the [security policy](https://github.com/Mefju08/Migration-Guard/blob/master/SECURITY.md) says which
  versions get fixes and how to report a vulnerability privately.

## Verifying a release

From 0.6.0 on, the packages attached to a [GitHub release](https://github.com/Mefju08/Migration-Guard/releases) have a
signed attestation that this repository's workflow built them, and every `.nupkg` has an SBOM (CycloneDX). Check them
with the [GitHub CLI](https://cli.github.com), with the version in place of `X.Y.Z`:

```bash
gh release download vX.Y.Z -R Mefju08/Migration-Guard --pattern "MigrationGuard.Tool.X.Y.Z.nupkg"

# where the package was built
gh attestation verify MigrationGuard.Tool.X.Y.Z.nupkg -R Mefju08/Migration-Guard

# its list of components
gh attestation verify MigrationGuard.Tool.X.Y.Z.nupkg -R Mefju08/Migration-Guard \
    --predicate-type https://cyclonedx.org/bom
```

**Use the file from the GitHub release, not the one from nuget.org.** nuget.org adds its own signature to every
package, which changes the file, so its copy does not match the attestation.

## Building

```bash
dotnet build MigrationGuard.sln
dotnet test  MigrationGuard.sln
```

Requires the .NET 11 SDK; the full test suite also needs the .NET and ASP.NET Core runtimes 8, 10 and 11. CI (build + test + pack) runs in [GitHub Actions](https://github.com/Mefju08/Migration-Guard/blob/master/.github/workflows/ci.yml).
Design decisions live in [docs/adr](https://github.com/Mefju08/Migration-Guard/blob/master/docs/adr), and a running decision log in [docs/NOTES.md](https://github.com/Mefju08/Migration-Guard/blob/master/docs/NOTES.md).

## License

MIT.
