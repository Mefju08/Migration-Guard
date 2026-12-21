# ADR-005 — Source locations

- **Status**: Accepted
- **Date**: 2026-12-21
- **Related**: ADR-001 (semantic model, not Roslyn or SQL), ADR-002 (assembly loading, fail-safe exit codes), SPEC §2, §4, §8

## Context

A finding named only the migration. The README promised annotations in pull requests through SARIF, and GitHub needs
a file and a line for that. The analysis reads a compiled assembly (ADR-001), so the location has to come from there
too, and whatever goes wrong with it must not change what is found or the exit code (ADR-002).

| Option | Cost and risk |
|---|---|
| No change: migration name only | None. Annotations do not work. |
| **A. A builder that notes the calling statement, with the first line of `Up` as the fallback** | Small. The loader calls the protected `Up`, which every migration has to override. |
| B. Only the first line of `Up` | Smallest. Every finding of a large migration points at the same place. |
| C. Match the IL of `Up` to the operations by order | Larger. Wrong for loops, conditions and helper methods. |
| D. Look for `<id>.cs` in the repository | No symbols needed, but it guesses from a naming convention and has no line. |

## Decision

Option A.

- **Collecting.** `MigrationLoader` runs `Up` with a `MigrationBuilder` whose `Operations` property, which every
  builder method adds through, looks for `Up` on the call stack. That is what `Migration.UpOperations` does with a
  plain builder (EF Core 8, 10 and 11). The statement in `Up` is reported also when the operation comes from a loop,
  a lambda or a helper method. If an `Up` calls `base.Up`, the operations of the base point into the base's file.
- **Overridden `UpOperations`.** EF Core executes what the property returns, so such a migration is read through it
  and gets only the fallback.
- **Reading lines.** `System.Reflection.Metadata`, part of the runtime, reads the portable symbols next to the
  assembly or embedded in it. No Roslyn, no source files, no new package.
- **Fallback.** The runtime can optimize the frame of `Up` away (a helper called last, with tiered compilation off).
  The finding then points at the first line of `Up`; the engine does the same for a project rule that gives no
  location.
- **No usable symbols** — missing, damaged, from another build, the old Windows format, or an assembly loaded from
  memory — means no location. Findings and exit code stay the same.
- **Whole-migration rules** (MC0007, MC0008, MC0009, MC0010) point at the first operation that triggered them.
- `Down` is not located: no rule reports an operation from it.

### From the build machine's path to the repository's

Symbols contain the path of the machine that compiled them, or `/_/...` from a deterministic CI build. The CLI maps
it once, before any report. The root is the nearest directory with `.git`, starting from the current directory.

1. A path under the root becomes relative.
2. Otherwise the longest ending of the path that exists under the root. This covers `/_/...`, another checkout
   directory and a Windows build read on Linux.
3. Otherwise the recorded path stays, in SARIF as an absolute `file://` address, and a note says so.

The path comes from the analyzed assembly, so the tool does not look for files outside the root and ignores endings
with `..` or a drive. `MigrationGuard.Testing` prints the path unchanged, because an IDE can open it. Paths that do
not match a file end up in the report as recorded; that can reveal a build machine's folder names.

### SARIF, checked against GitHub

Uploaded on 2026-12-21 with `github/codeql-action/upload-sarif@v4` (4.39.7) from a pull request, without any analysis
of the default branch:

| Upload | Result | Consequence |
|---|---|---|
| Results without `physicalLocation` | The whole file is rejected: `locationFromSarifResult: expected a physical location` | A result without a location stays in the file, with a warning in SARIF and on stderr |
| Relative `uri`, `uriBaseId` `%SRCROOT%`, `startLine` | Accepted; a finding on a line of the diff gets a comment there | The format the tool writes |
| Results with `suppressions` | Opened as ordinary alerts | `[SafeToRun]` acknowledgements are `note` notifications, not results |
| One result with `file:///app/...` | Accepted; the alert shows that address | Step 3 of the mapping keeps the absolute address |
| Rules without `shortDescription` | Accepted; the alert has an empty title | Every rule carries `shortDescription`, `fullDescription` and `help` |

A result without a location is not dropped and gets no invented path: the first would be a false "clean" and the
second would hide the problem. `originalUriBaseIds` describes `%SRCROOT%` in words, so the machine's own path is not
uploaded. `partialFingerprints` are left to `upload-sarif`, which computes them from the checkout.

`.github/workflows/code-scanning.yml` repeats the accepted upload on every pull request of this repository.

## Consequences

- `Diagnostic` and `MigrationInfo` carry an optional `SourceLocation`; hand-built ones work without it.
- The loader depends on two EF Core facts: `Up(MigrationBuilder)` and the virtual `MigrationBuilder.Operations`. The
  tests on EF Core 8, 10 and 11 pin both.
- Other SARIF consumers no longer see acknowledged findings as suppressed results.
