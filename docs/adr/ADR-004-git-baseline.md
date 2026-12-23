# ADR-004 — Baseline from a git ref

- **Status**: Accepted
- **Date**: 2026-12-21
- **Related**: ADR-002 (assembly loading, fail-safe exit codes), ADR-007 (`--release-ref`), SPEC §4 (baseline), §8 (dependencies, no parsing)

## Context

Adopting MigrationGuard in a project with history needs a way to say "judge only the new migrations".
Until 0.5.0 that was a baseline *file*, which has to be generated, committed and kept. In a pull request
the answer is already in the repository: a migration is new when the target branch does not have it.

The CLI reads a compiled assembly, while "new" is a fact about source history. The two have to be joined
so that an uncertain answer ends in analysis or in exit 2, never in a skipped migration (ADR-002).

| Option | Cost and risk |
|---|---|
| Baseline file only | No new code. The file must be generated and maintained. |
| **A. `git` process, ids from the ref's tree** | Small. Needs `git` on `PATH` and the ref's history in CI. |
| B. In-process git library (e.g. LibGit2Sharp) | Native binaries in the tool package, against SPEC §8 on dependencies. |
| C. Second assembly built from the ref | No git, but every pipeline has to build the project twice. |

## Decision

Option A, as the CLI flag `--baseline-ref <ref>`. There is no `migrationguard.json` key and no equivalent
in `MigrationGuard.Testing`. (ADR-007 adds a second git option, `--release-ref`, and plans that one for the package.)

- **What is new**: a migration whose id is in no `[Migration("...")]` attribute of any `.cs` file in the
  ref's tree. The whole tree is searched, wherever in the repository the tool runs.
- **How**: `git rev-parse --verify --quiet <ref>^{commit}`, then `git grep` for the attribute at the
  resolved SHA. No checkout, and no C# parsing.
- **Combination**: the ids join those of the baseline file, count as *baselined* in the report, and a
  note always states how many were found on which commit, even when it is zero.
- **One deployment**: the migrations the ref does not have are taken as deployed together. On EF Core 9 they then share a
  transaction, and MC0007 names the migration whose schema locks a data change holds. With a ref that is older than the
  target database this can name a migration that was deployed before; no finding appears or disappears because of it.
  With `--release-ref` it is what the release does not have, also when the baseline skips it (ADR-007).
- **Where**: git runs in the current directory, like any other CI step. The directory of `--assembly`
  would not do: published output or a downloaded artifact is often outside the repository.
- **Failures are exit 2**: git not on `PATH`, a ref that does not resolve to a commit, any other git
  error (its own message is passed on), a git process running over two minutes, an empty value, and the
  combination with `--write-baseline`.

### Running git on input we do not control

The ref comes from pipeline configuration, and the current directory is the checkout under analysis,
possibly somebody else's pull request.

- Arguments are passed as a list, without a shell. A ref starting with `-` is refused before git starts,
  because git would read it as an option and some options run a command (`--open-files-in-pager`).
- git is resolved from the absolute entries of `PATH`. Starting a process by bare name also looks in the
  current directory; on Windows a `git.exe` committed to the repository was run instead of git.
- git runs with `safe.bareRepository=explicit`. A directory laid out like a bare repository can be
  committed; run from inside it, git took the refs from there and every migration counted as known.
- git runs with `core.hooksPath=/dev/null` and `core.fsmonitor=false`. Comparing with the checkout (ADR-007) can write the index,
  which runs a hook, and some teams keep their hooks in the repository.
- The output of `rev-parse` must be exactly one object id. `^HEAD` exits 0 and prints `^<sha>`.

This is hardening, not a sandbox: the tool executes code from the target assembly anyway (ADR-002).

### No network

The tool does not fetch; providing history is the pipeline's job (`fetch-depth: 0`). In a partial clone
(`--filter=blob:none`) git itself would download the missing files, so the tool sets
`GIT_NO_LAZY_FETCH=1` and such a run ends with exit 2. A git too old to know the variable ignores it.

## Consequences

- An old migration *edited* on the branch is skipped: its id is on the ref. EF Core does not re-run an
  applied migration, so the change only affects new databases.
- When the ref is `HEAD` itself (a push to the target branch), everything is skipped and the run is
  clean. The flag is meant for pull requests; the note and the counters show that nothing was analyzed.
- An id that is not a string literal (`[Migration(Ids.First)]`) is not found, so the migration is
  analyzed. EF Core generates a literal in the `.Designer.cs` file.
- An attribute that is commented out on the ref counts as present. That only matters if a migration with
  the same timestamp and name is added later.
- `git grep` runs with `-a`: repositories often mark generated files `-diff`, and git then treats them as
  binary. A UTF-16 source file is still not matched, so its migration is analyzed.
