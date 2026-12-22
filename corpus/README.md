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
| `../tools/MigrationGuard.Corpus/` | The runner: reads the migrations with the code of the tool, checks the results, writes the summary |

No code of the projects is copied here. A result has the ids of migrations, the kinds of their operations, and for
every finding the rule, the index of the operation, and the file and line in the project's repository. It has no SQL
and no names of tables or columns.

## Running it

By hand, from the Actions tab or with the GitHub CLI:

```bash
gh workflow run corpus.yml                                             # every included project
gh workflow run corpus.yml -f projects="ErsatzTV/legacy"               # some projects, also a reserve one
```

Every project has a job of its own. The job is red when the project could not be analyzed, and the summary of the run says
how far it got. The results are artifacts of the run. A result is written by code we do not trust: it can be
false, so its form is checked and the name of the project is taken from the manifest.

A run takes every table as small, which is the default of the tool, and then every table as large
(`findingsWithLargeTables`), because MC0008 and MC0011 report nothing otherwise. The version of the database is the default
of the tool: PostgreSQL 16, SQL Server 2022, MySQL 8.

## Adding or changing a project

- `commit` is a full SHA. `status` is `included`, `reserve` (runs only when named) or `excluded`; `note` then says why.
- `hosts` names what a restore may reach besides `api.nuget.org`, each with a reason. The summary shows the names that the proxy
  refused. The build has no network, and a project that needs one there stays out.
- Do not weaken the sandbox to make a project build. A changed limit needs a reason and a green `Corpus isolation` workflow.

## What a verdict means

For the report that follows, every finding gets one of three verdicts. A verdict is given once for a shape of an operation (the
rule, the database, the kind of the operation and whatever else the message depends on) and counts as often as the shape
occurs.

- **False** when at least one of these holds: the message is not true for this operation, database and version; the risk cannot
  occur, for example because the migration itself created the table; the migration already does what the advice says.
- **True** when the message is true, assuming a deployment without downtime and a table with data. What the
  message says about locks is compared with the [lock matrix](../docs/evidence/lock-matrix.md), not with an opinion.
- **Uncertain** when two independent readings disagree or the repository does not say enough. It counts as false.

For MC0001 and MC0002 nobody knows which release of the application was running, so the finding is true when the column or
table existed before the migration.
