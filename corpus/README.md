# Corpus of public EF Core projects

Real migrations of public projects, analyzed with the tool from this repository. They show how often a rule is wrong,
which the lock lab cannot tell ([ADR-006](../docs/adr/ADR-006-evidence-for-rules.md)).

The projects were chosen on purpose, not at random: different databases, versions of EF Core and ways to write
migrations. The numbers describe these projects and not all EF Core projects.

> **Do not build the projects on your own machine, not even in Docker.** Restoring packages and building a project
> execute its code, and the analysis executes its migrations. The only place for that is a disposable machine of GitHub
> Actions, inside [`run/sandbox.sh`](run/sandbox.sh).

## What is here

| Path | What it is |
|---|---|
| `manifest.json` | The projects: repository, commit, license, SDK image, what to build and which DbContext to read |
| `run/sandbox.sh` | Runs code we do not trust in disposable containers; its header says what it does and does not stop |
| `run/project.sh` | Takes one project through the sandbox: source, restore, build, analysis, result |
| `hostile/` | Our own hostile project and the test that every attack fails |
| `verdicts/` | What two independent readings said about every shape of a finding |
| `../tools/MigrationGuard.Corpus/` | The runner: reads the migrations with the code of the tool, checks the results, writes the summary |

The result is [`docs/evidence/corpus-report.md`](../docs/evidence/corpus-report.md).

No code of the projects is copied here. A result has the ids of migrations, the kinds of their operations, and for
every finding the rule, the index and the shape of the operation, and the file and line in the project's repository. For a
drop or a rename it also has up to three places of the project that still mention the name. It has no SQL and no names of
tables or columns.

## Running it

By hand, from the Actions tab or with the GitHub CLI:

```bash
gh workflow run corpus.yml                                             # every included project
gh workflow run corpus.yml -f projects="ErsatzTV/legacy"               # some projects, also a reserve one
```

Every project has a job of its own. The job is red when the project could not be analyzed, and the summary of the run says
how far it got. The results are artifacts of the run. A result is written by code we do not trust: it can be
false, so its form is checked and the name of the project is taken from the manifest.

Every DbContext is analyzed more than once (`runs`): with every table as small, which is the default of the tool, and with
every table as large, because MC0008 and MC0011 report nothing otherwise. SQL Server repeats both for Enterprise and
Standard, because a repository does not say which edition its database has. The version of the database is the default of
the tool: PostgreSQL 16, SQL Server 2022, MySQL 8.

The findings are the ones a user of the tool gets. The runner starts the tool itself for every run and compares: a
different finding makes the project red.

## The version before a migration

`--release-ref` compares a drop or a rename with the version that runs on the database
([ADR-007](../docs/adr/ADR-007-release-context.md)). The corpus does it for every migration, with two releases:

- **The commit before.** Commits are those of the main line (`--first-parent`), so a merged branch is one deployment. The
  release is the commit before the one that brought the migration, with the sources and the snapshot of that day. EF Core
  writes the drop when the model changes, so the release nearly always still maps the object.
- **One release later.** The release is the commit itself, but its migrations do not have the drop yet. This is what an author
  sees who follows the advice of MC0001. It is made up: the project did not deploy it like that.

The runner compares the first one with what the tool itself says with `--release-ref`. MC0019 is judged with the snapshot of the
same commit. A commit that cannot stand for a release is counted with the reason.

The sandbox fetches the whole history for this, and the analysis may take 40 minutes instead of 10: the tool starts once more
for every commit that drops or renames something, and searches all sources of the version before.

## Adding or changing a project

- `commit` is a full SHA. `status` is `included`, `reserve` (runs only when named) or `excluded`; `note` then says why.
- `hosts` names what a restore may reach besides `api.nuget.org`, each with a reason. The summary shows the names that the proxy
  refused. The build has no network, and a project that needs one there stays out.
- Do not weaken the sandbox to make a project build. A changed limit needs a reason and a green `Corpus isolation` workflow.

## What a verdict means

Every finding gets one of three verdicts. A verdict is given once for a rule, a database, its edition and the shape of the
operation, and it counts as often as they occur.

- **False** when at least one of these holds: the message is not true for this operation, database and version; the risk cannot
  occur, for example because the migration itself created the table; the migration already does what the advice says.
- **True** when the message is true, assuming a deployment without downtime and a table with data. What the
  message says about locks is compared with the [lock matrix](../docs/evidence/lock-matrix.md), not with an opinion.
- **Uncertain** when two independent readings disagree or the repository does not say enough. It counts as false.

For MC0001 and MC0002 nobody knows which release of the application was running, so the finding is true when the column or
table existed before the migration.

## Shapes and independent findings

A shape is the kind of the operation with the features that decide the verdict, for example
`AddColumnOperation; default=now(); message=5d41402a; table=existing; type=date`. A type or a default that is not a well-known one is written as
a hash, so that it is told apart but not shown.
[`OperationShape.cs`](../tools/MigrationGuard.Corpus/OperationShape.cs) has the features of every rule. A rule that
depends on something new needs a new feature there. The same holds when both readers say that findings of one shape differ:
the feature is added, and new readers read the shapes that changed. When only the two readings differ, the verdict stays
uncertain and nobody reads again. `message` is a hash of what the rule says, without the names in it:
when the text of a rule changes, its old verdicts do not fit any more and have to be given again.

One migration that renames sixty columns says as much about a rule as one that renames a single column. So
findings of one rule and one shape in one migration count as one **independent** finding. A project that supports several databases
has the same change for each of them; in the total for all databases it counts once. The name of the
migration decides what the same change is, so two unrelated ones with one name, such as `InitialCreate`, count once too.

## The report

```bash
dotnet run --project tools/MigrationGuard.Corpus -f net11.0 -- report corpus/manifest.json <directory with results> corpus/verdicts
```

It only reads results, so it can run anywhere. It ends with exit code 1 when an included project was not analyzed or a
shape has no verdict, and then lists the missing shapes, each with a link to an example. A verdict file is a list of:

```json
{
  "rule": "MC0011", "engine": "postgresql", "edition": null,
  "shape": "AddColumnOperation; default=now(); message=5d41402a; table=existing; type=date",
  "first": "False", "second": "False",
  "reason": "why"
}
```

`first` and `second` are the two readings: `True`, `False` or `Uncertain`. When they differ, the verdict is uncertain.

`sample` instead of `report`, with a size and a seed at the end, prints random verdicts for a person to check:
[`docs/evidence/verdict-sample.md`](../docs/evidence/verdict-sample.md). The same seed always draws the same ones. Editions with the same verdict are one row.
