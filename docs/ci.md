# Reports for CI

`migration-check` can print its findings as annotations and write several reports in one run. `--report` and the formats
`github`, `azure` and `markdown` are newer than version 0.6.0.

| Option | What it does |
|---|---|
| `--format <format>` | What goes to the output. The default is `text`. |
| `--report <format>=<file>` | Also writes a file. Can be repeated, with a different file each time. |

| Format | Content |
|---|---|
| `text` | The report for people. |
| `sarif` | SARIF 2.1.0 for code scanning. |
| `github` | The text report, then annotations for GitHub Actions. |
| `azure` | The text report, then issues for Azure Pipelines. |
| `markdown` | A page for the summary of a job. |

You choose the format. The tool does not look at where it runs.

## Exit codes and files

| Exit code | Meaning | Files of `--report` |
|---|---|---|
| 0 | No findings of severity Error | Written |
| 1 | At least one finding of severity Error | Written |
| 2 | The analysis failed or is incomplete | None |

An existing file is deleted before the analysis starts, so after exit code 2 there is no report, not even the one of an
earlier run. The reason is in the log. The one exception is a command line that the tool cannot read, such as an unknown
option or an invalid `--report`: then it deletes nothing. A report cannot replace the file of `--assembly` or `--config`.

A file that cannot be written gives exit code 2, too.

## GitHub Actions

```yaml
jobs:
  migrations:
    runs-on: ubuntu-latest
    permissions:
      contents: read
      security-events: write        # only for the upload of SARIF
    steps:
      - uses: actions/checkout@v4
        with:
          fetch-depth: 0            # --baseline-ref needs the target branch
      - uses: actions/setup-dotnet@v4
        with:
          dotnet-version: 10.0.x

      - run: dotnet build src/MyApp/MyApp.csproj -c Release
      - run: dotnet tool install --global MigrationGuard.Tool

      - name: Check the migrations
        env:
          BASE_REF: ${{ github.base_ref }}   # through env, because the name of a branch is untrusted input
        run: |
          migration-check \
            --assembly src/MyApp/bin/Release/net10.0/MyApp.dll \
            --context AppDbContext \
            --config migrationguard.json \
            --baseline-ref "origin/$BASE_REF" \
            --format github \
            --report "markdown=$GITHUB_STEP_SUMMARY" \
            --report sarif=migrationguard.sarif

      - uses: github/codeql-action/upload-sarif@v4
        if: ${{ !cancelled() && hashFiles('migrationguard.sarif') != '' }}
        with:
          sarif_file: migrationguard.sarif
```

This is for a workflow that runs on `pull_request`. Without a pull request `github.base_ref` is empty; leave
`--baseline-ref` out there. The step fails on exit code 1 or 2, and the condition of the upload lets it run after exit
code 1 and skips it when there is no file.

- **Annotations need no permission.** They also work for a pull request from a fork, where the upload of SARIF does not.
  You can use both, but then a finding can appear twice.
- **At most 10 annotations of each kind are shown per step.** That is a limit of GitHub. The tool writes 9 errors, 9
  warnings and 9 notices, and the tenth says how many are left. The log has all of them.
- **The summary has a limit of 1 MiB.** The tool ends the page before that and says how many findings it shows.
- **`--report "markdown=$GITHUB_STEP_SUMMARY"` replaces what the same step wrote there before.** Summaries of other steps
  are separate files.
- A finding whose file is not in the repository has an annotation without a place in the code. The path is in its text.
  See [Files and lines](../README.md#files-and-lines).

## Azure Pipelines

**Not tried in a real pipeline.** The commands follow Microsoft's
[documentation](https://learn.microsoft.com/en-us/azure/devops/pipelines/scripts/logging-commands) and the source of the
[agent](https://github.com/microsoft/azure-pipelines-agent), and tests read them the way the agent does. If something
looks wrong in yours, please open an issue.

```yaml
steps:
  - checkout: self
    fetchDepth: 0
  - script: dotnet build src/MyApp/MyApp.csproj -c Release
  - script: dotnet tool install --tool-path "$(Agent.TempDirectory)/tools" MigrationGuard.Tool

  - bash: |
      exit_code=0
      "$AGENT_TEMPDIRECTORY/tools/migration-check" \
        --assembly src/MyApp/bin/Release/net10.0/MyApp.dll \
        --context AppDbContext \
        --config migrationguard.json \
        --format azure \
        --report "markdown=$AGENT_TEMPDIRECTORY/MigrationGuard.md" || exit_code=$?
      if [ -f "$AGENT_TEMPDIRECTORY/MigrationGuard.md" ]; then
        echo "##vso[task.uploadsummary]$AGENT_TEMPDIRECTORY/MigrationGuard.md"
      fi
      exit $exit_code
    displayName: Check the migrations
```

- Errors and warnings become issues of the task. There is no issue type for information, so findings of severity Info are
  only in the log and in the summary.
- The documentation describes the issues of a task and does not mention pull requests, so do not count on comments there.
- A `%` is written as `%AZP25`. If you set `DECODE_PERCENTS` to `false`, the agent shows it that way.

## Names in the log

Both platforms look for commands in everything a step prints, and a report contains names from your migrations. The tool
writes such text so that it is not a command: `##[` and `##vso` with `\u0023` in place of the second `#`, and `::` at the
start of a line with `\u003A` in place of the second colon. This applies to every format and to error messages. Tools that
read SARIF get the original text back.

The output has the encoding of the console, and the files of `--report` are always UTF-8. On Windows the console often has
an older code page, which cannot show every character. If a name in an annotation looks wrong there, run `chcp 65001`
before the tool.

It does not make an assembly you do not trust safe. The tool runs the code of the migrations, and that code can print
commands itself. See the [security policy](../SECURITY.md).
