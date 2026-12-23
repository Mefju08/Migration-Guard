# MigrationGuard

**Catch dangerous EF Core migrations before they reach production.** MigrationGuard reads your
migrations and fails the build when one contains an operation that is risky on a live database.

```
20260716160227_DropCustomerBio
  MC0001 error: Drops column "Bio" from "Customers". During a rolling deploy, old app instances still read/write this column.
      at: tests/MigrationGuard.Fixtures/Migrations/20260716160227_DropCustomerBio.cs:13
      safe: Expand → migrate → contract, in two releases. (1) Remove the property and add a migration. Delete only DropColumn from it; if the column is NOT NULL and has no default in the database, put AlterColumn with defaultValue in its place, otherwise the new version cannot insert rows. (2) Deploy it everywhere. (3) In the next release add an empty migration and write DropColumn in it.
      docs: https://github.com/Mefju08/Migration-Guard/blob/v0.8.0/docs/rules/MC0001.md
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
MigrationGuard found 23 issues in 17 of 25 migrations:

20260716160205_CreateCustomerEmailIndex
  MC0003 error: Creates index "IX_Customers_Email" on "Customers". On PostgreSQL a plain index build holds table locks for the duration of the build.
      at: /src/tests/MigrationGuard.Fixtures/Migrations/20260716160205_CreateCustomerEmailIndex.cs:13
      safe: Build the index without holding a write lock: configure it with IsCreatedConcurrently() in the model, or use migrationBuilder.Sql("CREATE INDEX CONCURRENTLY ...", suppressTransaction: true). …
      docs: https://github.com/Mefju08/Migration-Guard/blob/v0.8.0/docs/rules/MC0003.md

20260716160227_DropCustomerBio
  MC0001 error: Drops column "Bio" from "Customers". During a rolling deploy, old app instances still read/write this column.
      at: /src/tests/MigrationGuard.Fixtures/Migrations/20260716160227_DropCustomerBio.cs:13
      safe: Expand → migrate → contract, in two releases. (1) Remove the property and add a migration. Delete only DropColumn from it; if the column is NOT NULL and has no default in the database, put AlterColumn with defaultValue in its place, otherwise the new version cannot insert rows. …
      docs: https://github.com/Mefju08/Migration-Guard/blob/v0.8.0/docs/rules/MC0001.md

…

Summary: 16 error(s), 5 warning(s), 2 info, 2 acknowledged.
Coverage: rules ran on 32 of 33 operations; 1 raw SQL operation(s) were not analyzed.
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

MC0003 recognizes that annotation and stays silent. On SQL Server the counterpart is `IsCreatedOnline()`. It needs an
[edition with online operations](https://github.com/Mefju08/Migration-Guard/blob/master/docs/rules/MC0003.md#the-edition-sql-server)
and a migration of its own, because the locks of an earlier operation would last for the whole build. You can also write the statement yourself:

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
    o.Severity("MC0006", Severity.Warning);  // report, don't fail
    o.Disable("MC0017");                     // off entirely
});
```

Only **Error** fails the build. `Warning` and `Info` are advisory — to see them, use the CLI or the
non-throwing `MigrationCheck.Analyze<AppDbContext>()`, which returns the `AnalysisResult` instead.

---

## Adopting on an existing project

A repo with existing migrations will light up on the first run — those migrations already shipped, and
rewriting history helps nobody. Baseline them: list their ids in a JSON file and MigrationGuard
only judges what you write from now on. It still reads the old migrations, for what they say about the columns that a new
one changes; one that cannot be read does not fail the run.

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
migration-check --assembly bin/Debug/net10.0/MyApp.dll --context AppDbContext \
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
migration-check --assembly bin/Release/net10.0/MyApp.dll --context AppDbContext \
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

migration-check \
    --assembly src/MyApp/bin/Release/net10.0/MyApp.dll \
    --context AppDbContext \
    --config migrationguard.json
```

Installed as a local tool, from a `dotnet-tools.json` manifest, the command is `dotnet migration-check`.

| Option | Required | Meaning |
|---|---|---|
| `--assembly` | yes | Path to the compiled assembly containing the migrations |
| `--context` | yes | DbContext name — simple (`AppDbContext`) or full |
| `--config` | no | Path to `migrationguard.json`; without it the provider is auto-detected from the assembly's references (a default version is assumed — a `note:` says so), falling back to provider-agnostic rules only |
| `--format` | no | `text` (default), `sarif`, `github`, `azure` or `markdown` |
| `--report` | no | Also write a report to a file, as `<format>=<file>`. Can be repeated |
| `--write-baseline` | no | Write every discovered migration id to this file and exit — adoption in an existing project |
| `--baseline-ref` | no | Skip migrations already present on this git ref, e.g. `origin/main`. Runs `git` in the current directory, so run the tool inside the repository, with the ref fetched (`fetch-depth: 0` in GitHub Actions). Cannot be combined with `--write-baseline` |

The report is the same as in the [quick start](#quick-start), with paths relative to the repository.
`[SafeToRun]` acknowledgements stay visible for audit:

```
…

acknowledged by [SafeToRun] (2):
  MC0003 20260716160326_CreateOrderTotalIndexSafe — Orders is small in this fixture; a blocking index build is acceptable here.
  …

Summary: 16 error(s), 5 warning(s), 2 info, 0 not analyzed, 2 acknowledged.
Coverage: rules ran on 32 of 33 operations; 1 raw SQL operation(s) were not analyzed.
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

**Or run the CLI with `--format github` or `--format azure`** and get annotations without any extra permission.
[Reports for CI](https://github.com/Mefju08/Migration-Guard/blob/master/docs/ci.md) has complete examples for GitHub Actions and Azure
Pipelines, with a summary page and several reports from one run.

**Or upload SARIF to GitHub code scanning:**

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
          migration-check \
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
          migration-check \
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
  "severity": { "MC0006": "warning", "MC0017": "none" },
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
| [MC0003](https://github.com/Mefju08/Migration-Guard/blob/master/docs/rules/MC0003.md) | Error (PG, SQL Server) | Creating an index (blocking build); Warning for an online index that an earlier operation makes blocking |
| [MC0004](https://github.com/Mefju08/Migration-Guard/blob/master/docs/rules/MC0004.md) | Error (PG, SQL Server) / Warning (MySQL) | Making a column NOT NULL (blocking scan / Sch-M lock / in-place rebuild) |
| [MC0005](https://github.com/Mefju08/Migration-Guard/blob/master/docs/rules/MC0005.md) | Error (PG, SQL Server, MySQL) | Changing a column type (table rewrite); Warning when the effect of the change is not certain |
| [MC0006](https://github.com/Mefju08/Migration-Guard/blob/master/docs/rules/MC0006.md) | Error (PG, SQL Server, MySQL) | Adding a foreign key to an existing table (validation under lock) |
| [MC0007](https://github.com/Mefju08/Migration-Guard/blob/master/docs/rules/MC0007.md) | Warning | Data change (UPDATE/DELETE) inside a migration |
| [MC0008](https://github.com/Mefju08/Migration-Guard/blob/master/docs/rules/MC0008.md) | Info | No `lock_timeout` on a large table |
| [MC0009](https://github.com/Mefju08/Migration-Guard/blob/master/docs/rules/MC0009.md) | Warning | `Down` would destroy data that `Up` backfilled; Info when that depends on raw SQL |
| [MC0010](https://github.com/Mefju08/Migration-Guard/blob/master/docs/rules/MC0010.md) | Info | Raw SQL that cannot be analyzed |
| [MC0011](https://github.com/Mefju08/Migration-Guard/blob/master/docs/rules/MC0011.md) | Warning (PG, SQL Server) | Adding a NOT NULL column with a default to a large table; Error when the SQL Server edition is `standard` |
| [MC0012](https://github.com/Mefju08/Migration-Guard/blob/master/docs/rules/MC0012.md) | Error (PG, SQL Server, MySQL) | Adding a check constraint (validation under lock; on MySQL a copy of the table) |
| [MC0013](https://github.com/Mefju08/Migration-Guard/blob/master/docs/rules/MC0013.md) | Error (PG, SQL Server, MySQL) | Adding a stored generated column (table rewrite) |
| [MC0014](https://github.com/Mefju08/Migration-Guard/blob/master/docs/rules/MC0014.md) | Error (PG, SQL Server, MySQL) | Adding an identity/auto-incrementing column (table rewrite) |
| [MC0015](https://github.com/Mefju08/Migration-Guard/blob/master/docs/rules/MC0015.md) | Error (PG, SQL Server) | Adding a unique constraint (index build under the strongest lock) |
| [MC0016](https://github.com/Mefju08/Migration-Guard/blob/master/docs/rules/MC0016.md) | Warning (PG) | Adding a `json` column (docs recommend `jsonb`) |
| [MC0017](https://github.com/Mefju08/Migration-Guard/blob/master/docs/rules/MC0017.md) | Info | Non-unique index over more than three columns |
| [MC0018](https://github.com/Mefju08/Migration-Guard/blob/master/docs/rules/MC0018.md) | Warning (PG) | Dropping an index (an ACCESS EXCLUSIVE lock that has to wait for running queries and lasts until the transaction ends; also fires on the implicit drop when EF replaces an index) |

The databases in brackets are the ones a rule covers; a rule without them runs on all three, and MC0001, MC0002, MC0007,
MC0009, MC0010 and MC0017 also without a provider. Rules about locks and rewrites are silent for a table created in the same
migration, because nobody uses it yet. Still reported are an online index that the edition rejects, and a foreign key to an
existing table when raw SQL may have filled the new one before.

Each rule's page states what EF generates, why it hurts, the safe alternative with code, and where the facts come from:
the official documentation or our own measurement.

### Measured, not assumed

The [lock matrix](https://github.com/Mefju08/Migration-Guard/blob/master/docs/evidence/lock-matrix.md) shows what each operation
does to a table in use: the lock, whether others can read and write in the meantime, and whether the work grows with the
table. It covers PostgreSQL 15 to 19, SQL Server 2017 to 2025 in both kinds of edition, and MySQL 8.4 and 9.7, with the SQL
that EF Core generates. The advice of the rules is measured there, too, and so are the known cases where a rule and the
measurement disagree. The tests of this repository compare the rules with it. What an Error has to prove is in
[ADR-006](https://github.com/Mefju08/Migration-Guard/blob/master/docs/adr/ADR-006-evidence-for-rules.md).

### Checked on real projects

The [corpus report](https://github.com/Mefju08/Migration-Guard/blob/master/docs/evidence/corpus-report.md) shows how often the rules
are wrong. It covers 1,818 migrations of 13 public projects. With SQL Server counted as Enterprise, and
every table as large for MC0008 and MC0011:

| Severity | Findings | False | Uncertain |
|---|---|---|---|
| Error | 1,673 | 0 | 0 |
| Warning | 674 | 1 | 1 |
| Info | 1,861 | 8 | 78 |

What these numbers do not say:

- **They describe these projects, not yours.** The projects were chosen on purpose, not at random. The rules were corrected with
  them, so another project can bring a case that none of them has.
- **A language model judged the findings**, in two independent readings. No person has checked the verdicts yet.
- **They do not count what the rules miss.** 24% of the migrations contain raw SQL, which MigrationGuard does not understand.
- **Some samples are small**, and MC0013, MC0015 and MC0016 had no finding at all. The report marks every small sample.

### Providers

- **PostgreSQL** — all 18 rules.
- **SQL Server** — all rules except MC0016 and MC0018. ALTER TABLE takes a Sch-M lock, which blocks reads as well as writes, and
  new constraints are validated under it (safe path: `WITH NOCHECK`, then a re-check).
  - **Set the `edition`.** `ONLINE = ON` needs the features of Enterprise. With `"edition": "standard"` (also for Web and
    Express) the rules advise a maintenance window, and an index with `IsCreatedOnline()` is an Error, because the migration
    fails. Without the key the advice covers both.
  - Azure SQL was not measured.
- **MySQL** — MC0004, MC0005, MC0006, MC0012 (from version 8), MC0013 and MC0014 cover locks and rewrites. MySQL is unusually
  online, so creating or dropping an index (MC0003, MC0018), adding a unique constraint (MC0015) and adding a column with a
  default (MC0011) are not reported.

  | EF Core provider | Versions |
  |---|---|
  | `Pomelo.EntityFrameworkCore.MySql` | 8, 9 |
  | `Microting.EntityFrameworkCore.MySql` | 9, 10, 11 |
  | `MySql.EntityFrameworkCore` (Oracle) | 8, 9, 10 |

  Oracle's provider generates other SQL for some operations, so MC0013 is silent for it and MC0014 for a column with a default
  value. The pages of the two rules say why.
- **MariaDB is not covered.** Its online DDL differs and was not measured. Migrations do not say whether they run on MySQL or on
  MariaDB, because the same provider package serves both, so on MariaDB the rules for MySQL can be wrong. `"provider": "mariadb"` counts
  as an unknown provider.
- **Unknown / other** — only the rules that do not depend on the database (MC0001, MC0002, MC0007, MC0009, MC0010, MC0017).

**Auto-detection.** If you don't set a provider, MigrationGuard detects it from the assemblies your
migrations reference (Npgsql → PostgreSQL, `Microsoft.EntityFrameworkCore.SqlServer` → SQL Server,
the three packages above → MySQL) and assumes a default version, saying so in a `note:`. Neither the server version nor
the edition can be detected, so set them (`o.Provider = DbProvider.PostgreSql(17)`, or `"provider"` and `"providerVersion"` in
`migrationguard.json`) to drive the rules that depend on them. Detection deliberately does nothing when the
references are ambiguous (more than one provider) or when you set `DbProvider.Unknown()` on purpose.

### Migrations that share a transaction

A lock lasts until its transaction ends, so an advice such as "validate the constraint in the next migration" helps only when
the next migration has a transaction of its own. With EF Core 8, 10 and 11 it does. **EF Core 9 runs all pending migrations in
one transaction** on PostgreSQL and SQL Server. MigrationGuard reads the EF Core version your migrations are compiled against,
and for version 9 the advice says what to do instead. If you deploy with another version than you compile with, follow
the one you deploy with.

With `--baseline-ref` the new migrations count as one deployment. On EF Core 9, MC0007 then names the other new migrations that
change the schema in the same transaction, and on SQL Server MC0003 reports an online index when an earlier new migration
keeps a lock.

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
recommends (`SET lock_timeout`, `CREATE`/`DROP INDEX CONCURRENTLY`, and on SQL Server a statement with `ONLINE = ON`) are
recognized and not reported; the [rule page](https://github.com/Mefju08/Migration-Guard/blob/master/docs/rules/MC0010.md) has the exact list.

## Limits

- **It is an analyzer, not a runner.** It does not change your migrations, run them, or set timeouts and retries. MC0008 advises
  a `lock_timeout`; setting it is up to the migration.
- **What EF Core has no operation for** arrives as raw SQL, and MC0010 reports it: exclusion constraints, renamed enum
  values, a renamed schema.
- **It does not know your database.** Size, traffic and deployment order are yours to judge; `largeTables`, `edition` and
  `[SafeToRun]` are how you tell it.

## Packages

| Package | Install it in | Purpose |
|---------|---------------|---------|
| `MigrationGuard.Testing` | your test project | `MigrationCheck.Assert<TContext>()` |
| `MigrationGuard.Annotations` | the project owning your migrations | `[SafeToRun]` (netstandard2.0, zero deps) |
| `MigrationGuard.Tool` | global or local tool | `migration-check` |
| `MigrationGuard.Core` | — | Engine, rules, provider profiles; comes with the others |

## Compatibility

.NET 8, 9, 10 and 11 with EF Core 8 through 11. `MigrationGuard.Testing` and `MigrationGuard.Core`
target `net8.0` and need EF Core 8.0.10 or later; your project's newer EF Core is used as-is.
`MigrationGuard.Tool` ships `net8.0`, `net10.0` and `net11.0` builds and runs on the newest installed
runtime. The repository's tests exercise EF Core 8 through 11. The providers for MySQL are listed under [Providers](#providers).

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
