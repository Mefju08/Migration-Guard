# ADR-007 — Release context

- **Status**: Accepted
- **Date**: 2026-12-23
- **Related**: ADR-001 (semantic model), ADR-002 (assembly loading), ADR-004 (git), ADR-006 (severities), SPEC §4, §5, §8

## Context

MC0001 and MC0002 reported an Error for every dropped or renamed column and table. That is right for a drop that comes too early
and wrong for the last step of expand/contract, where nobody uses the column any more. Both look the same in the migration.
What tells them apart is the version that runs on the database: does it still use the object?

Tried with migrations that `dotnet ef` of EF Core 8, 9, 10 and 11 generated:

- The model of the previous *migration* does not help. EF Core generates the drop from the difference to it, so it always has
  the column.
- The model of the last migration that was *released* does. After the property was removed and that was deployed, it no longer
  has the column.
- That model can be wrong. When two branches add a migration each and git merges them, the model of the later one does not have
  the changes of the other. The model snapshot has both.
- No model shows raw SQL, views, other applications, or a property that came back without a migration.

A false "safe" is worse than a false alarm: it lets a deployment break the running version.

## Decision

### Where the release comes from

The user names it: `--release-ref <ref>`, the tag or commit of the version that **runs** on the database. The target branch is not
the same, because a change can be merged and not deployed.

| Source | What it knows | |
|---|---|---|
| **Model of the last released migration**, compiled into the analyzed assembly | The model at the time it was created | Used, when the snapshot confirms it |
| **Snapshot on the ref** | The model after merges, but as C# text | Used to confirm: its lines have to equal those of the migration's designer file |
| Assembly built from the release | The same as the snapshot | Every pipeline would build twice (ADR-004, option C) |
| Model of the running `DbContext` | Also code released without a migration | Needs the configuration of the application |

The migrations on the ref are found as in ADR-004. An id that cannot be read there is harmless for a baseline, but here a released
migration would count as new. So a file on the ref that is named after a migration without a readable id makes the release uncertain.

The CLI reads a model with the EF Core next to the target: a second copy of `MigrationGuard.Core` is loaded into a context of its
own together with it, and only plain data comes out. The EF Core of the tool cannot build every model of a later version.

Building a model takes some 60 ms, and an object that no model has would need all of them. An older model is therefore built only when
its designer file in the checkout has the name at the end of a string, or both `Address` and `Street` for `Address_Street`: EF Core
does not write out a name that it derives from a navigation and a property. The model of the release itself is always built. On 500 migrations this took the run
from 28 s to 2.3 s.

### Verdicts

The question is whether the release maps the object under the name it has in the database before the deployment. Renames in
migrations that are not released yet are undone first. Names are compared ignoring case, and a missing schema fits every schema.

| What the release says | Result | `ReleaseVerdict` |
|---|---|---|
| No release was given | Error, as before | – |
| The comparison is not possible; a note says why | Error, as before | `NotCompared` |
| Its model maps the object | **Error** | `StillMapped` |
| No model up to the release ever mapped it, e.g. a table from raw SQL | Error, as before | `NeverMapped` |
| Its model does not map the object, but the sources of the release or the raw SQL of its migrations mention the name, or not all of them could be read | **Warning** with the places | `Unconfirmed` |
| Its model does not map the object, an earlier one did or a later migration adds it, and nothing mentions it | **No finding**; listed in the report | `NotUsed` |

- "No finding" leaves a trace: every report has the section `Checked against release <ref> (<sha>)` with these operations and with
  what was not checked. It is a property of the result (`AnalysisResult.Release`), not a finding with a low severity, so it cannot
  be raised, acknowledged or counted.
- The search looks for whole words, ignoring case, in every file of the ref except the generated migration files of this context:
  column and property, or table and entity. It proves nothing about how a word is used. A common name such as `Status` nearly
  always ends in a Warning, which does not fail the build and shows the places.
- In raw SQL only the names in the database count. A statement that only changes rows is left out: the backfill of MC0002's advice
  names the old column and leaves nothing behind that uses it.
- What a released migration ran is read from the analyzed assembly. A migration file that was edited after the release is therefore
  searched like a source, and an operation type that EF Core does not define counts as something that could not be searched. Without
  a known provider nothing is compared, because a migration can run SQL for one provider only.
- `Unconfirmed` is an Error lowered by a doubt, not a rule that is often wrong. The 10% limit of ADR-006 does not apply to it.
- A configured severity applies to the rule. It can lower a doubt, but not raise it above Warning. `none` disables the rule.

### What is analyzed

- Migrations on the ref are deployed, so they are skipped like those of a baseline: not judged, but read as history (ADR-002). With
  `--baseline-ref` as well, both sets are.
- A migration that is not released, but skipped by the baseline, is still read, because it may have renamed or created the object. If
  it cannot be read, the comparison is not possible; the run does not fail because of it.
- Everything the release does not have is taken as deployed together (ADR-004, "One deployment"), also what the baseline skips.

### Failures

- A ref that names no commit, an empty value, no git, the combination with `--write-baseline` and any git error are exit 2, as in ADR-004.
  So is content missing from a partial clone.
- The search of the sources has a limit of two minutes. When it is exceeded, the operations that depend on it stay Errors and a note
  gives the reason. Exit 2 would make the option unusable in a very large repository, although the models alone already answer most
  questions, and a Warning would let a drop pass that nobody searched for.

### Git in the test package

`MigrationGuard.Testing` has the same comparison as `o.ReleaseRef`. This changes the sentence of ADR-004 that the package has no
equivalent of the git options; `--baseline-ref` still has none.

- A passing test shows neither warnings nor the section of the release. `Assert` therefore also throws on an unconfirmed verdict,
  unless the user lowered the severity of the rule below Error, and `o.Report` receives the full report of every run.
- The repository is the one around `AppContext.BaseDirectory`, i.e. the output directory of the test. The current directory depends on
  the test runner. A test that was copied out of the repository fails with the message of git.
- The models are read in the process of the test, which already runs on the EF Core of the user.
- The package uses internal types of `MigrationGuard.Core`, so it depends on exactly its own version of it (`[x.y.z]`).
- The report is not encoded for the logs of CI platforms, unlike that of the CLI: a test runs code of the analyzed project anyway.

## Consequences

- The last step of expand/contract passes without `[SafeToRun]`, and the first step taken too late is still an Error.
- One release is compared. When several versions run at the same time, run the tool once for each of them.
- Code that stopped using a column without a migration still has it in its model, so the drop stays an Error. The advice says how to take
  the column out of the model.
- The ref has to be the running version. With an older one, an object that only the newer version uses looks as if it had been added
  after the release, and nothing contradicts it. A ref from the deployment is safer than one written into the code.
- After two branches were merged, releases stay uncertain until one contains an empty migration, which brings model and snapshot
  together again.
- Not searched: submodules, the content behind Git LFS pointers, and names outside ASCII in files with a legacy code page. The report says so.
- SQL that a released migration runs under another condition, such as an environment variable, is seen only when the condition holds
  during the analysis.
- Paths of the release appear in findings. They come from a commit that can be somebody else's, so every report of the CLI encodes
  them like the names from the assembly.
