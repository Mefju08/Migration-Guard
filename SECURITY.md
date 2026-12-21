# Security policy

## Reporting a vulnerability

Please report it privately:
[open a security advisory](https://github.com/Mefju08/Migration-Guard/security/advisories/new) on GitHub. Do not
open a public issue for it.

Helpful to include: the package and its version, the .NET and EF Core versions, and the smallest example that shows
the problem.

One person maintains this project, so there is no guaranteed response time. The advisory is where you get the answer
and, once a fix is released, the credit if you want it.

## Supported versions

Only the newest minor version gets security fixes, as a patch release.

## What to expect from the tool

- **It runs the code it analyzes.** `migration-check` and `MigrationCheck` load your migrations assembly, create the
  migrations and call their `Up` and `Down`. Do not run them on an assembly you do not trust, for example one built
  from a stranger's pull request in a job that has access to secrets.
- **The tool itself does not connect to a database.** It reads the operations your migrations describe and never
  executes them, so it needs no connection string.
- **Its report can contain paths from the build machine.** They come from the debug symbols of the assembly.

These are how the tool works, not vulnerabilities. A way to make it report a dangerous migration as safe is an
ordinary bug: please open an issue.
