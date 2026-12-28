# MigrationGuard — running notes

Chronological decision log kept during implementation (per SPEC §8). Newest entries at the bottom of each phase.

## Phase 0 — SPIKE (assembly loading)

- **Toolchain**: .NET SDKs 8.0.423 / 9.0.316 / 10.0.x installed; runtimes for net8/9/10 present. `dotnet ef` global tool 10.0.2 (works against net8.0 / EF Core 8 & 9 projects). git 2.55.
- **Package ID check**: `dotnet package search MigrationGuard --exact-match` → *No results found*. The `MigrationGuard` NuGet ID is **free**. Proceeding with the name.
- **Spike location**: throwaway code lived in the session scratchpad (`phase0-spike/{target,target9,host}`), not committed — SPEC §7 allows throwaway code and §3 fixes the solution layout. The loader source and exact results are reproduced in `docs/adr/ADR-002-assembly-loading.md`.
- **Result**: ALC loading path **works**. Version mismatch (target newer than host) is the one real failure mode and is mitigable by redirecting the EF Core contract assemblies to the host's copy version-agnostically. Full findings + gate decision in ADR-002.
- **Gate decision**: proceed to Phase 1. The Tool (Phase 4) is viable, but `MigrationGuard.Testing` remains the guaranteed primary path. See ADR-002 §Decision.

## Phase 1 — Core engine + 3 rules

- **ADR-001** written (semantic model, not Roslyn/SQL).
- **Projects**: `MigrationGuard.Annotations` (netstandard2.0, only `[SafeToRun]`, zero deps), `MigrationGuard.Core` (net8.0, EF Core Relational 8.0.10), `MigrationGuard.Core.Tests` (xUnit 2.9.2, plain `Assert`). `Directory.Build.props` sets LangVersion latest / Nullable / TreatWarningsAsErrors / Deterministic / SourceLink / package metadata.
- **Rules**: MC0001 (DropColumn/DropTable, agnostic, Error), MC0002 (Rename column/table, agnostic, Error), MC0003 (CreateIndex, provider-aware, Error).
- **Provider-aware silence**: implemented via the profile, not a hardcoded "agnostic rules" list. `UnknownProviderProfile` answers every provider-specific capability conservatively (`IndexCreationBlocksWrites = false`), so provider-specific rules stay silent on unknown providers — matches SPEC §6 without inventing behavior.
- **MC0003 scope**: fires on every `CreateIndexOperation` on PostgreSQL. EF's model has no "concurrent index" (CONCURRENTLY cannot run in a transaction); a raw `CREATE INDEX CONCURRENTLY` shows up as a `SqlOperation`, not a `CreateIndexOperation`, so there is no false positive.
- **Engine responsibilities**: `[SafeToRun]` suppression, baseline skip and severity overrides are applied by `MigrationAnalyzer` (rules stay pure). Only `Error` counts toward `HasErrors` / exit code 1.
- **Config**: `ConfigLoader.Parse/Load` (System.Text.Json, reflection-based — no AOT here). `ConfigLoader.DefaultPostgreSqlVersion = 16` when the provider is named but the version is omitted. ⚠️ TODO(Phase 3): revisit this default once version-dependent rules (MC0011 etc.) exist — a high default can mask a rewrite risk on old PG; may switch to conservative or required.
- **Tests**: 26 passing. Each rule has triggering / non-triggering / (via engine) suppressed-by-SafeToRun coverage; plus baseline, severity-override, config-loader and reader tests.
- **SourceLink**: local builds emit 4 "repository has no remote" warnings (MSBuild task warnings, not compiler — not promoted by TreatWarningsAsErrors). Expected until a GitHub `origin` remote exists; resolved in CI (Phase 4). Adding the remote + push is the human's job (git policy).
- ⚠️ **Phase 2 decision to surface**: the headline API `MigrationGuard.Assert<AppDbContext>()` needs a type literally named `MigrationGuard`. The library uses `MigrationGuard.*` namespaces, so a `MigrationGuard` type + `MigrationGuard` namespace across referenced assemblies risks a CS0434 type/namespace conflict for consumers. Will verify empirically and present options (rename entry vs. relocate namespaces vs. global-namespace entry) at the Phase 2 boundary rather than silently deviating (per working rule 5).

## Phase 2 — Testing package + fixtures

- **Entry-point decision resolved** (the Phase 1 flag): verified CS0434 empirically; maintainer chose `MigrationCheck.Assert<T>()` (namespace `MigrationGuard.Testing`), mirroring the `dotnet migration-check` CLI. Branded `MigrationGuard.*` namespaces kept. See ADR-003.
- **`MigrationGuard.Testing`**: `MigrationCheck.Assert<TContext>()` (throws `MigrationGuardException` with the formatted report iff any Error-severity diagnostic) + `MigrationCheck.Analyze<TContext>()` (non-throwing, returns `AnalysisResult`). Throw gate = `HasErrors` (mirrors CLI exit code 1); warnings/info are advisory in the assertion path. `MigrationLoader` (Core) reflects `Migration` types → `MigrationInfo` via the semantic model, filtered by `[DbContext]`, no database.
- **Core additions**: `MigrationGuardOptions` (fluent builder), `DiagnosticFormatter` (compiler-style report), `BaselineLoader` (JSON id list).
- **`MigrationGuard.Fixtures`**: real `dotnet ef` (EF 8) migrations — `InitialCreate` (FK index → MC0003, baselined), `AddCustomerPhone` (clean), `CreateCustomerEmailIndex` (MC0003), `DropCustomerBio` (MC0001), `RenameOrderNotes` (MC0002 — EF 8 generated a true `RenameColumn`, no hand-edit), `CreateOrderTotalIndexSafe` (MC0003 + `[SafeToRun]` → suppressed).
- **End-to-end (`MigrationGuard.Testing.Tests`, 6 tests)**: with baseline, exactly MC0001/MC0002/MC0003 on the three expected migrations; `[SafeToRun]` suppression, baseline skip, unknown-provider silence of MC0003, severity-downgrade → no throw, and the thrown message is the formatted report. DoD §1 satisfied. Total suite: 32 tests green.
- **Baseline file**: `migrationguard.baseline.json` copied to test output; `MigrationCheck` resolves a relative baseline path against cwd then the context assembly directory. The baselined id (`20260716160115_InitialCreate`) is hard-coded to the committed fixtures; regenerating fixtures would require updating it.

## Phase 3 — Remaining rules + docs

- **Rules MC0004–MC0011** implemented; `MigrationAnalyzer.DefaultRules()` now wires all 11.
- **Provider profiles** reworked to virtual-with-conservative-defaults: base `ProviderProfile` returns silent/no-op for every capability, so unknown providers run only agnostic rules without guessing. `PostgreSqlProfile` overrides verified behaviors; new `SqlServerProfile` overrides only what's documented; `DbProvider.SqlServer` + config `"sqlserver"` mapping added.
- **Facts research (official docs)**:
  - PostgreSQL (postgresql.org `sql-altertable`/`sql-createindex`): confirmed CREATE INDEX write-lock, SET NOT NULL full scan + valid-CHECK skip, ALTER TYPE rewrite + binary-coercible exception (varchar↔text/widening), ADD FK SHARE ROW EXCLUSIVE + NOT VALID/VALIDATE, non-volatile ADD COLUMN default = metadata-only (PG 11+). All quoted in `docs/rules/*.md`.
  - SQL Server (learn.microsoft.com `create-index`): `ONLINE=OFF` applies table locks; online index ops are **edition-limited**; nonclustered offline nuance. Per facts policy → **MC0003 on SQL Server = Warning** (not Error). The add-NOT-NULL-column metadata behavior could **not** be cleanly verified → **MC0011 SQL Server = Warning + `⚠️ TODO: verify`**, never claims safe. PG-specific mitigations (MC0004/5/6) intentionally **not** reused for SQL Server (stay silent) rather than invent equivalents.
- **Severity per facts policy**: MC0001/2 (Error, deployment-safety), MC0003 (Error PG / Warning SQL Server), MC0004/5 (Error PG-only), MC0006 (Warning PG-only), MC0007 (Warning agnostic), MC0008 (Info), MC0009 (Warning agnostic), MC0010 (Info), MC0011 (Warning). MC0005 conservative no-rewrite allow-list = only clearly-documented varchar cases.
- **Tests**: 60 Core (+34 for the new rules incl. trigger/non-trigger/provider-silence) + 6 e2e = **66 green**. Fixed stale ConfigLoader test (`"sqlserver"` is now a supported provider).
- **Docs**: `docs/rules/MC0001.md`…`MC0011.md`, each with what EF generates, why it hurts, safe alternative + code, and official links (or an honest note where a rule is a deployment pattern, not a DB-behavior fact).
- **Default PG/SQL Server versions** (`ConfigLoader`): 16 / 2022 when omitted. PG version default TODO from Phase 1 now matters for MC0011 — 16 assumes modern PG (metadata-only path); documented in MC0011.

## Phase 4 — CLI tool + CI

- **`MigrationGuard.Tool`** (`dotnet migration-check`, `PackAsTool`): `System.CommandLine` 2.0.0 (GA), options `--assembly --context --config --format text|sarif`. `ToolRunner` (internal, `InternalsVisibleTo` the tests) is the testable pipeline; `Program.cs` is thin wiring. Exit codes 0/1/2 per SPEC §4; **any unanalyzable migration → exit 2** (ADR-002 fail-safe), read defensively per-migration via new `MigrationLoader.DiscoverMigrationTypes` + `Read`.
- **ALC loader** (`MigrationsLoadContext`): the Phase 0 mechanism, version-agnostic redirect of the EF Core trio **and** `MigrationGuard.Core`/`.Annotations` to the host (so `[SafeToRun]` reads as host's type). Added a **fallback probe next to the target assembly** for app-local deps whose `deps.json` doesn't drive the resolver.
- **Fixtures fix discovered by running the tool**: a classlib doesn't copy NuGet deps to output (`CopyLocalLockFileAssemblies` off by default), so Npgsql wasn't next to `Fixtures.dll` and `InitialCreate` (which references an Npgsql type) failed to load. Set `CopyLocalLockFileAssemblies=true` on Fixtures to mimic a real deployable app. The Phase 0 spike used an exe (which copies deps), masking this.
- **Output**: `ConsoleReport` (compiler-style text + optional ANSI, honors `NO_COLOR`/redirect); `SarifReport` (SARIF 2.1.0 via `JsonNode` for the `$schema` key; levels error/warning/note; helpUri per rule). Verified valid against the real Fixtures run.
- **`MigrationGuard.Tool.Tests`** (6 integration tests): drive `ToolRunner` against the compiled Fixtures assembly through the isolated ALC — analyzes every migration (0 unanalyzable, exit 1), valid SARIF, and exit-2 paths (missing/absent assembly, missing context, bad format). Fixtures referenced with `ReferenceOutputAssembly=false` so it's built but **not** loaded into the test's default ALC (keeps the isolation test honest).
- **CI** (`.github/workflows/ci.yml`): restore → build (Release) → test → `dotnet pack` → upload. `fetch-depth: 0` for SourceLink; `GITHUB_ACTIONS=true` turns on `ContinuousIntegrationBuild` (deterministic).
- **Packaging**: `dotnet pack` produces exactly **4 packages** (+ 4 `.snupkg`) — Annotations, Core, Testing, Tool; test/fixture projects excluded (`IsPackable=false`). Tool nupkg verified as a global tool (`DotnetToolSettings.xml`, `migration-check`). SourceLink emits URLs on CI (remote present); locally it warns (no remote) but pack succeeds.
- **README.md** written (two usage modes, rule catalog, config, providers, packages, exit codes).
- **Full suite: 72 tests green** (60 Core + 6 Testing + 6 Tool).

## Fixture coverage (post-Phase 4 expansion)

`MigrationGuard.Fixtures` now carries **12 real `dotnet ef`-generated migrations** that collectively
exercise **all 11 rules** end-to-end (guarded by the `Fixtures_ExerciseEveryRule` test, which compares
the fired rule ids against `MigrationAnalyzer.DefaultRules()` — adding a rule without a fixture fails it).

| Migration | Rules fired (PG 16) | Notes |
|---|---|---|
| `InitialCreate` | MC0003 | FK index; baselined in the baseline test |
| `AddCustomerPhone` | — | nullable AddColumn, clean |
| `CreateCustomerEmailIndex` | MC0003 | |
| `DropCustomerBio` | MC0001 | |
| `RenameOrderNotes` | MC0002 | EF 8 generated a true `RenameColumn` |
| `CreateOrderTotalIndexSafe` | — | MC0003 suppressed by `[SafeToRun]` |
| `MakeCustomerPhoneRequired` | MC0004 | nullable → NOT NULL |
| `AddCustomerReferral` | MC0003, MC0006 | self-FK on an existing table + its index |
| `AddOrderQuantity` | — | **constant default on PG 11+ → metadata-only, verified safe** |
| `WidenOrderQuantity` | MC0005 | int → bigint rewrite |
| `AddOrderCreatedAt` | MC0011* | `defaultValueSql "now()"` (volatile); *only when the table is declared large |
| `AddOrderSummaryWithBackfill` | MC0007, MC0009, MC0010 | hand-added `Sql("UPDATE …")` backfill next to a schema change |

MC0008 fires per-migration whenever a declared large table is touched without a `lock_timeout`
(12 diagnostics when both tables are large) — covered by dedicated large-table tests.

Notable: the fixtures pin the **version-aware** MC0011 fact both ways on the *same* real migration —
`AddOrderQuantity` is silent on PG 16 (constant default = metadata-only) and fires on PG 10.

### SQL Server fixtures (second context)

`SqlServerFixturesContext` + **7 migrations** generated with the SQL Server provider
(`Migrations/SqlServer/`, `--context SqlServerFixturesContext`). Both contexts live in one assembly;
`MigrationLoader` separates them by the `[DbContext]` attribute — itself asserted by
`Contexts_AreIsolatedByDbContextAttribute`. This closes the "SqlServerProfile has no e2e" gap.

| Migration | Rules fired (SQL Server 2022) | Proves |
|---|---|---|
| `SqlInitialCreate` | — | CreateTable only |
| `SqlCreateProductNameIndex` | MC0003 (**Warning**) | index build is Warning on SQL Server, not Error |
| `SqlMakeProductCodeRequired` | — | **MC0004 stays silent** (PG-specific mechanism) |
| `SqlWidenProductAmount` | — | **MC0005 stays silent** (no verified no-rewrite list) |
| `SqlAddProductCategory` | MC0003 (Warning) | **MC0006 stays silent**; only the index is flagged |
| `SqlDropProductLegacy` | MC0001 (Error) | provider-agnostic rules still fire |
| `SqlAddProductVersion` | MC0011* (Warning) | **constant default is flagged on SQL Server** though the same shape is silent on PG 16 |

The MC0003 severity split and the MC0011 constant-default contrast are asserted directly
(`SqlServer_IndexCreation_IsWarningNotError` vs `PostgreSql_IndexCreation_IsError`;
`SqlServer_ConstantDefaultOnLargeTable_ReportsMC0011` vs `LargeTable_ConstantDefaultOnPostgres16_DoesNotReportMC0011`).
The Tool also has an integration test loading the SQL Server context through the isolated ALC, proving
the loader resolves a *different* provider out of the same target assembly.

**Still PG-only by design**: MC0002/MC0007/MC0009/MC0010 are provider-agnostic (identical code path),
so they are exercised by the PostgreSQL fixtures + unit tests rather than duplicated on SQL Server.

## strong_migrations parity (post-v1 extension)

Benchmarked the catalog against `strong_migrations`' **24 checks** (list read from its README, not from
memory). 6 are inapplicable to EF Core (`force: true` = ActiveRecord-only; exclusion constraint and
enum rename have no EF operation → surface via MC0010; 3 are MySQL/MariaDB-only). Of the remaining
**18 applicable checks, we now cover all 18** — 10 were already covered, and this extension closed the rest:

| Added | Rule | Verified fact |
|---|---|---|
| Adding a check constraint | **MC0012** (Error, PG) | scan under `ACCESS EXCLUSIVE`; `NOT VALID` + `VALIDATE` (`SHARE UPDATE EXCLUSIVE`) |
| Adding a stored generated column | **MC0013** (Error, PG) | "a stored generated column … will cause the entire table and its indexes to be rewritten"; virtual is exempt |
| Adding an identity/auto-increment column | **MC0014** (Error, PG) | same sentence: "an identity column … rewritten". Detected via the provider's `Npgsql:ValueGenerationStrategy` annotation |
| Adding a unique constraint | **MC0015** (Error, PG) | "most forms of ADD table_constraint require an ACCESS EXCLUSIVE lock" (FK is the documented exception); safe path `ADD CONSTRAINT … UNIQUE USING INDEX` |
| Adding a json column | **MC0016** (Warning, PG) | only the documented recommendation ("most applications should prefer … jsonb", "jsonb also supports indexing") |
| Non-unique index > 3 columns | **MC0017** (Info) | none — explicitly labelled a *design guideline*, not a DB fact |
| Backfilling data (standalone) | **MC0007** broadened | fires for any UPDATE/DELETE, with a stronger message when mixed with schema changes |

**Rule facts policy in action on MC0016**: `strong_migrations` blocks `json` columns because `json`
allegedly lacks equality operators (breaking `DISTINCT`/`GROUP BY`). That claim could **not** be
confirmed on PostgreSQL's official *JSON Types* page, and arguing from the docs' silence is not
verification — so MC0016 asserts only the documented *recommendation*, sits at Warning, and carries a
`⚠️ TODO: verify` for the stronger claim. Same posture for SQL Server: MC0012–MC0016 stay silent there.

**Disabling a rule** (the last feature delta) is now closed: `Severity.None` was added to the enum
(`None = 0`, Info/Warning/Error renumbered — nothing persists severities as ints, and no code compares
them by order, so the renumber is safe). A rule overridden to `None` is **skipped without being run**,
and any diagnostic that resolves to `None` is dropped defensively. Surfaces:
`o.Disable("MC0017")` (sugar over `Severity(id, Severity.None)`) and `"severity": { "MC0017": "none" }`
— deliberately reusing the existing `severity` key rather than inventing a `disabled` array, since
`severity = none` is the same convention `.editorconfig` uses for diagnostics. `ConfigLoader` also
gained an `Enum.IsDefined` guard: `Enum.TryParse` accepts `"99"` and would otherwise yield an
undefined severity.

Remaining conscious deltas: EF has no operation for exclusion constraints / enum renames / schema
renames (MC0010 surfaces them as unanalyzable raw SQL), and MySQL is unsupported.

Totals after this extension: **17 rules**, **18 PostgreSQL + 7 SQL Server fixture migrations**,
**145 tests** (94 Core · 44 Testing · 7 Tool).

## Code review fixes (post-parity)

A full-recall review of the two parity commits surfaced 11 findings; 10 fixed, 1 deliberately declined.

**Real crash paths** — `WideIndexRule` dereferenced `CreateIndexOperation.Columns`, which EF declares
`null!`; it was the first rule to touch that property. `ToolRunner` compounded it: every stage was
guarded *except* `Analyze`/render, so a rule throwing would have killed the CLI with a stack trace and
a runtime-chosen exit code, bypassing the documented 0/1/2 and ADR-002's fail-safe. Fixed by matching
through an extended property pattern (`Columns.Length: > MaxRecommendedColumns`, null-safe) and by
wrapping the analysis stage → exit 2. `ToolRunner.Run` gained an optional `analyzer` parameter purely
as a test seam, so the new failure path is actually exercised rather than assumed.

**Rule-facts violation of our own policy** — MC0013's advice ("use a virtual generated column") was
quoted from `/docs/current/` while `PostgreSqlProfile.Version` was ignored. Virtual generated columns
were added in **PostgreSQL 18** (verified in the 18.0 release notes: *"Allow generated columns to be
virtual, and make them the default"*), so on the default `providerVersion: 16` the advice was
unactionable. Now gated on `VirtualGeneratedColumnVersion = 18`, mirroring MC0011's gate on 11.

**Binary compatibility** — `Severity.None` had been added as `0`, renumbering Info/Warning/Error. Enum
constants are inlined into consumers' IL, so an assembly compiled against the previous Core would have
had `Severity.Error` silently reinterpreted as `Warning`. Changed to `None = -1`, which restores
Info=0/Warning=1/Error=2 and keeps `default(Severity) == Info`.

**False positives** — MC0007's broadening made the naive `Contains("UPDATE"/"DELETE")` reachable for
migrations with no data change: `ON DELETE CASCADE`, `AFTER UPDATE` triggers. `Ops.StartsStatement`
now anchors the keyword at a `;`-separated statement start — still a naive scan, not a parser (SPEC §8).

Also: MC0016 now catches a column *becoming* json via `AlterColumn` (but not one that already is);
`ConfigLoader` rejects numeric severity strings (`Enum.TryParse` accepts `"2"`, whose meaning is not a
contract); the baseline `FileNotFoundException` is documented on `MigrationCheck`; and the README's
"all 18 applicable checks are covered" was corrected to 17 fully + 1 partial (schema rename), matching
what this file already recorded.

**Declined**: collapsing MC0006/MC0012/MC0015 into a shared base. The three rules differ in operation
type, severity, message, safe-alternative source and profile gate — parameterizing all five would make
the abstraction as long as the concrete code and less readable (false DRY). Revisit if a fourth
constraint rule appears.

Totals after review: **161 tests** (109 Core · 44 Testing · 8 Tool).

## Usage documentation (README rewrite)

The README was an overview that read like a spec summary; rewritten as a usage-first guide: quick start
(install → one test → real output), a "a check fired, now what?" decision guide (fix / `[SafeToRun]` /
baseline / severity), adoption on an existing repo, CLI reference, CI with SARIF PR annotations,
configuration reference, custom rules, and how it works.

**Every output sample in it is real**, captured from this repo's fixtures rather than written by hand
(a throwaway test printed the thrown report; the CLI samples come from actual runs).

**Bug found while writing it** — now that `origin` exists, the hardcoded URLs were plainly wrong: the
repo is `Mefju08/Migration-Analyzer` on `master`, but the code said `Mefju08/MigrationGuard` on `main`.
That meant **every `docs:` link in every diagnostic was a 404**, plus the SARIF `helpUri`/`informationUri`
and the `RepositoryUrl`/`PackageProjectUrl` baked into all four nupkgs. Fixed and consolidated:
`RuleDocs.RepositoryUrl` is now the single source, which `SarifReport` reuses. Three tests pin it —
including `EveryRule_HasADocsPage`, which walks `DefaultRules()` and asserts a `docs/rules/{id}.md`
exists, mechanically enforcing DoD §2 (a rule can no longer ship without its page).

**The README's custom-rule example is a real test** (`CustomRuleTests`), not a snippet: it composes a
user rule with `DefaultRules()` through the public engine API and proves `[SafeToRun]` and severity
overrides work on custom rules exactly as on built-in ones — which is what backs the "custom checks →
`IMigrationRule`" parity claim. Documented honestly that `MigrationCheck.Assert` always uses the
built-in set, so custom rules mean composing `MigrationLoader` + `MigrationAnalyzer` yourself.

Totals: **168 tests** (112 Core · 48 Testing · 8 Tool).

## Publishing setup (pre-release)

Prepared the repo for the first nuget.org push. All four ids (`MigrationGuard.Core/.Testing/.Tool/
.Annotations`) verified free.

- **`LICENSE` added** (MIT, Mateusz Górny, 2026). `PackageLicenseExpression=MIT` was already declared —
  the package asserted a license the repo did not contain.
- **Version pinned to `0.1.0`, deliberately pre-1.0.** Publishing is a one-way door: nuget.org never
  lets a version be deleted (only unlisted) and the same number can never be re-uploaded. The public API
  just moved twice (the `MigrationCheck` naming, the `Severity` renumber caught in review), so 1.0.0
  would freeze it — including the enum values — before anyone has used it.
- **`PackageReadmeFile`** + `Directory.Build.targets` packing `README.md` into every package (in
  `.targets`, not `.props`, so `IsPackable` from the test projects is already known). Without it the
  nuget.org pages would render empty.
- **README links made absolute** — nuget.org does not resolve relative links, so every `docs/rules/*.md`
  link would have 404'd on the package pages. Absolute URLs behave identically on GitHub.
- **`.github/workflows/release.yml`** — tag-driven (`v*`); version comes from the tag via
  `-p:Version=`, not from the props, so a release is always what was tagged. Tests gate the push.
- **Trusted Publishing (OIDC) instead of an API key.** No long-lived credential is stored anywhere:
  GitHub issues a short-lived OIDC token, nuget.org verifies it against the policy and returns a
  temporary key ([docs](https://learn.microsoft.com/nuget/nuget-org/trusted-publishing)). Details that
  shaped the workflow:
  - `permissions: id-token: write` on the job, `NuGet/login@v1` (`id: login`) →
    `${{ steps.login.outputs.NUGET_API_KEY }}`.
  - The temporary key lives **one hour** and each token yields **exactly one** key, so the login step is
    deliberately placed *last*, right before the push — after restore/build/test/pack have succeeded —
    rather than at the top of the job.
  - The `user:` input is the nuget.org **profile name, not an email**; kept in `secrets.NUGET_USER`
    (per the docs' recommendation) — it is an identifier, not a credential.
  - The policy's *Workflow file* field takes **`release.yml`** — the filename only, no
    `.github/workflows/` prefix.

Verified on the real artifacts: version `0.1.0`, `<license type="expression">MIT</license>`,
`<readme>README.md</readme>` present in all four, per-package descriptions, `repository` carrying the
SourceLink commit SHA, and `MigrationGuard.Testing` correctly depending on `MigrationGuard.Core 0.1.0`.

Left to the human (account + outward-facing, by policy): create the nuget.org account, add the
trusted-publishing policy (owner `Mefju08`, repo `Migration-Analyzer`, workflow `release.yml`, no
environment), set the `NUGET_USER` secret to the nuget.org profile name, then
`git tag v0.1.0 && git push origin v0.1.0`.

Caveats recorded from the docs, not assumed:
- Trusted Publishing is **rolling out gradually** — if the option is absent from the account, it is not
  available yet and the API-key workflow (git history, commit `ce08643`) is the fallback.
- A new policy can be **provisionally active for 7 days** (typically for private repos) until the first
  successful publish supplies the repo/owner ids from GitHub; if nothing is published in that window the
  policy goes inactive, and the window can be restarted at any time.
- The docs describe policies as **owner-scoped** ("applies to all packages owned by the selected
  owner") but do not explicitly state whether the very first push of a brand-new package id is covered.
  If that push is rejected, one manual API-key push establishes ownership and trusted publishing takes
  over afterwards.

Worth doing once published: reserve the `MigrationGuard.*` id prefix on nuget.org so nobody can squat
`MigrationGuard.Anything`.

## First real-world use (2026-07-17)

Dogfooded `MigrationGuard.Testing` 0.1.0 in a production service — net10.0, EF Core 10.0.8, Npgsql.
Consumed from a local folder feed because 0.1.0 is not on nuget.org yet.

**It worked and it found real issues on the first run**: two blocking unique-index builds
(`IX_Tenants_Host`, `IX_Tenants_Name`) in a migration that had already shipped. All 5 of the project's
migrations were analyzed (`0 not analyzed`) in ~0.5 s with no database and no container.

Resolution followed the README's own decision guide: `Tenants` holds ~20 rows, so the finding is formally
correct but practically harmless — the honest answer is `[SafeToRun("MC0003", "Tenants holds ~20 rows …")]`
on that migration, **not** a baseline (which would have hidden every other rule on it too) and **not** a
severity override (which would have disabled MC0003 for future, genuinely dangerous migrations). Test
went green.

**What this validated for us** (recorded in ADR-002 § Field validation):
- The EF Core API surface the whole approach rests on is unchanged across **EF 8 → 10**, observed at
  runtime rather than argued.
- A net8.0/EF8 package is consumable from net10.0/EF10 via plain NuGet unification — the Testing path
  needs none of the ALC machinery.
- The package split earned its keep: `Annotations` (netstandard2.0, zero deps) is what the *production*
  Infrastructure project references for `[SafeToRun]`, while `Testing` stays in the test project.
- The host's test framework and package-management setup needed no special handling — the Testing
  package depends on no test framework, by design.

## Batch U1–U5 + czytelność raportu (2026-07-17, po review użyteczności)

Domknięcie trzech trybów „cichej zieleni" z review + reszta findings:

**U1 — zero migracji = błąd, nie „clean".** Testing: guard w `MigrationCheck.Analyze` (throw z
podpowiedzią o `MigrationsAssembly(...)`; opt-out `o.AllowNoMigrations`), nowa opcja
`o.MigrationsAssembly`. CLI: exit 2 z tą samą diagnozą; fixture `NoMigrationsContext` przypina e2e.
Świadomie NIE zrobione: rozwiązywanie kontekstu cross-assembly w CLI (split layout przez CLI wymaga
pary fixture'ów — roadmap) i flaga `--allow-no-migrations` (brak realnego przypadku w CI).

**U2 — unknown provider mówi.** `AnalysisResult.Notes` + nota z analyzera („provider not configured —
provider-specific rules did not run"); renderują ją oba raporty, także na czystym przebiegu CLI.

**U3 — baseline bez ręcznego przepisywania.** `MigrationCheck.WriteBaseline<TContext>(path)` i
`migration-check --write-baseline` — oba przez `MigrationLoader.DiscoverMigrationIds` (czyta tylko
atrybut `[Migration]`, więc działa nawet dla migracji o nierozwiązywalnych zależnościach); format z
komentarzami, który `BaselineLoader` czyta wprost (test round-trip: cała historia w baseline →
najostrzejsza analiza czysta). README: skrypty jq/PowerShell zastąpione generatorami.

**U4 — suppresje i baseline widoczne.** `AnalysisResult` niesie `Suppressed` (diagnostyka + POWÓD z
atrybutu), `BaselinedMigrationCount`, `AnalyzedMigrationCount`; analyzer je zbiera zamiast `continue`
w ciszy. Raport: sekcja `acknowledged by [SafeToRun] (N)` z powodami — uzasadnienia wyciszeń są teraz
w logu CI, nadużycie widać.

**U5 — MC0018 DropIndex.** Zweryfikowane cytaty: PG „A normal DROP INDEX acquires an ACCESS EXCLUSIVE
lock…" → Error z alternatywą `DROP INDEX CONCURRENTLY` (+ udokumentowane ograniczenia: UNIQUE/PK,
partycje, brak transakcji). SQL Server milczy zgodnie z polityką faktów: docs opisują ONLINE tylko dla
drop'ów klastrowych, żadnego faktu o blokowaniu przy nieklastrowych. Bonus walidacyjny: reguła od razu
znalazła **ukryty DropIndex w istniejącym fixturze** — EF przy zastępowaniu indeksu szerszym emituje
DropIndex+CreateIndex i dotąd nikt tego dropu nie widział (stąd `CreateWideOrderIndex` = MC0003+17+18).

**Mniejsze:** `Ops.StartsStatement` dzieli statementy poza literałami `'...'` (z escape `''`) i
komentarzami — `;` w literale nie fabrykuje statementu (6 nowych przypadków testowych, w tym kontrolne
„prawdziwy UPDATE obok literału nadal raportuje"). `RuleDocs.Link` wskazuje tag wersji własnego builda
(`/blob/v0.1.1/…`, fallback master) — linki w wydanym pakiecie przeżyją przenosiny plików na masterze;
release'y są tag-driven, więc tag zawsze istnieje.

**Raport przeprojektowany** (prośba usera o czytelność): nagłówek z licznikami
(„found 21 issues in 15 of 19 migrations"), findings grupowane per migracja (id raz, jako nagłówek —
nie powtarzane w każdej linii), sekcja acknowledged, rozszerzone Summary (`…, 1 acknowledged,
12 baselined`), `note:` konfiguracyjne i trailer z gotowym do wklejenia
`[SafeToRun("<id-pierwszego-błędu>", …)]`. Jedna struktura w `DiagnosticFormatter` (Testing) i
`ConsoleReport` (CLI + kolory + sekcja failures); SARIF bez zmian.

Testy: 206 → **232** (DropIndexRuleTests, ReportFormattingTests, AdoptionAndGuardTests,
BaselineAndGuardTests, roll-upy w MigrationAnalyzerTests, literały w DataAndSchemaRuleTests).

## CLI: hint dla brakujących zależności (2026-07-17, po walidacji polowej 0.1.1)

Walidacja 0.1.1 na serwisie produkcyjnym znalazła lukę użyteczności CLI: `--assembly` wycelowane w `bin`
**biblioteki klas** (classlib nie kopiuje zależności NuGet do output — 9 plików zamiast 72 w bin
aplikacji) kończyło się surowym `Could not load file or assembly '<internal package>'` bez
słowa o przyczynie. Ta sama przyczyna wychodzi trzema powierzchniami, zależnie od tego jak głęboko
siedzi brakujące assembly: (1) `failed to enumerate migrations` — RTLE z `GetTypes()`, gdy brakująca
paczka jest bazą typu (przypadek polowy); (2) `could not analyze` per migracja — FileNotFound przy
JIT ciała metody (przypadek Npgsql przy gołej dll); (3) mylące `DbContext not found`, gdy to sam typ
kontekstu nie mógł się załadować (dotąd RTLE było tam po cichu łykane — teraz dopisujemy przyczynę).

Fix: `ToolRunner.DescribeMissingDependency` (internal, testowane wprost) podpięte we wszystkie trzy
miejsca — nazywa brakujące assembly i podaje dwie drogi wyjścia (bin aplikacji / `dotnet publish` albo
`CopyLocalLockFileAssemblies` w classlibie). Wariant specjalny: brakujący `System.Runtime` to mismatch
runtime'u (ADR-002), nie zgubiona paczka — hint mówi wtedy o instalacji SDK i reinstalacji toola,
zamiast fałszywej rady o katalogu. Hint per-migracja idzie na **stderr** (stdout w trybie SARIF musi
zostać czystym JSON-em). Zweryfikowane na obu polowych repro; README sekcja CLI rozszerzona.
4 nowe testy (`MissingDependencyTests`) + wzmocniona asercja net8 w `Ef10TargetTests` → 205 przebiegów.

## Gap-closure batch (2026-07-17) — points 5 & 7 of the project analysis

**SQL Server upgraded from sketch to verified** (research: `ALTER TABLE (Transact-SQL)` page). Verified
and encoded: (a) "ALTER TABLE acquires a schema modify (Sch-M) lock" — enables MC0004 (Warning; scan
not spelled out, ONLINE=ON exists from 2016) and, combined with (b) "WITH CHECK is assumed for new
constraints", enables MC0006 (Warning) and MC0012 (Error) with the documented `WITH NOCHECK` escape and
its documented cost ("the query optimizer doesn't consider constraints defined WITH NOCHECK");
(c) the MC0011 TODO is **resolved**: 2012+/Enterprise/runtime-constant default = online, metadata-only —
edition unknowable from config, so still Warning, but the advice now states the documented escape.
Rule plumbing: `SetNotNullRisk/Severity` and `AddCheckConstraintRisk` moved to the profile (the old
hardcoded message claimed ACCESS EXCLUSIVE, a PG fact); gate renamed `SetNotNullScansTable` →
`AnalyzesSetNotNull` (the scan is a PG fact, not a contract). SQL Server e2e Theory updated to pin the
new behavior. Still silent on SQL Server (unverified): MC0005, MC0013–MC0016.

**MC0005 no-rewrite list extended** per the PostgreSQL **9.2 release notes** (verified, quoted in
MC0005.md): varchar/varbit widening or limit removal, numeric precision increase with the same scale or
unconstraining, and the analogous interval/timestamp/timestamptz cases; `varchar ↔ text` kept. New
internal `PgColumnType` parser (base name + modifiers, aliases normalized, mods mid-string like
`timestamp(3) with time zone`); `PgTextType` deleted. 16 new parameterized tests pin both directions —
narrowing/scale-change/cross-type still report.

**Ops.StartsStatement skips leading comments** (`--` and `/* */`) — closes the accepted false negative;
still a scan, not a parser (SPEC §8).

**API surface trimmed 40 → 22 public types**: all 17 rule classes + `SafeToRunReader` internalized
(users compose via `DefaultRules()` + `RuleIds`), `InternalsVisibleTo` for Core.Tests. Internal→public
later is non-breaking; the reverse is not — hence before 1.0.

**ALC × EF Core 10 — the biggest technical gap, closed with a surprise** (details in ADR-002):
a committed net10.0/EF10/Npgsql10 fixture revealed the first boundary is the **runtime TFM**, not EF —
a net8 process cannot load a net10-targeted assembly at all (fails safe, exit 2). Consequence:
**MigrationGuard.Tool multi-targets net8.0;net10.0** (like dotnet-ef); on the net10 host the
version-agnostic redirect works EF 10 → EF 8 (`0 not analyzed`, MC0001+MC0003). `Ef10TargetTests` runs
on both TFMs and pins both halves. CI/release workflows install SDK 8 + 10. NU1903 in the fixture
(vulnerable transitive `System.Security.Cryptography.Xml` 9.0.0 via the EF10 chain) fixed by a direct
bump to 10.0.10, not by NoWarn.

**Publication debuggability**: `release.yml` reads the nuget.org profile name from `vars.NUGET_USER`
(repository **variable**, not secret) — the name is public, and the 401 "no matching trust policy owned
by user ***" was undebuggable with the value masked. The policy fix itself is user-side: the `user:`
must be the **policy creator's** nuget.org profile name.

Deliberately NOT closed: MC0016's stronger json claim (still not found in official PG docs — the TODO
stands); MC0005 for SQL Server (no verified no-rewrite list).

Totals: **197 test runs** (130 Core · 49 Testing · 9 Tool×net8 · 9 Tool×net10); 4 packages, Tool nupkg
carries `tools/net8.0` + `tools/net10.0`.

## Definition of Done — status

1. ✅ `MigrationCheck.Assert<FixturesContext>()` fails with exactly the expected diagnostics; passes after `[SafeToRun]`/baseline/severity (Testing.Tests).
2. ✅ MC0001–MC0011 implemented, each with unit tests and a docs page.
3. ✅ ADR-001, ADR-002 (and ADR-003 for the entry-point decision) written.
4. ✅ `dotnet pack` produces 4 packages with SourceLink + deterministic build; CI workflow present (green pending first push — a human pushes/enables it).
5. ✅ The tool analyzes the Fixtures assembly from the command line and returns exit code 1 with readable output (verified manually + Tool.Tests).

### Follow-ups for the human (not code-side)
- Add the GitHub `origin` remote and push (git policy: human-only) — this clears the local SourceLink "no remote" warnings and activates CI.
- Optional: confirm SQL Server behaviors flagged `⚠️ TODO` in MC0005/MC0011 and lift them from conservative Warning if verified.

## P1 — MySQL, auto-detekcja providera, split-layout CLI (2026-07-19)

Batch "zasięgu" (0.3). Sześć commitów, wszystkie testy green (312 przebiegów: 193 Core, 77 Testing,
21+21 Tool×TFM).

**SQL Server — research negatywny (MC0005/MC0013).** Sprawdzono stronę Microsoft "Specify computed
columns in a table" (PERSISTED) i ALTER TABLE/ALTER COLUMN: żadna nie dokumentuje kosztu rebuild/lock
przy dodaniu PERSISTED ani listy no-rewrite dla zmiany typu. Zgodnie z polityką faktów obie reguły
milczą dla SQL Server; wynik negatywny zapisany datą, by nie powtarzać researchu.

**Profil MySQL (Pomelo) — z cytatów MySQL 8.4 "InnoDB Online DDL Operations".** MySQL jest wyjątkowo
online, więc część reguł celowo milczy: MC0003/MC0018 (index create/drop permit concurrent DML),
MC0011 (ADD COLUMN INSTANT od 8.0), MC0012/MC0015 (brak zweryfikowanego faktu), MC0016 (jeden typ
json). Firują: MC0004 (Warning — rebuild in place, writes continue), MC0005 (Error — COPY-only),
MC0006 (Warning — COPY pod foreign_key_checks), MC0013 (STORED rebuild), MC0014 (AUTO_INCREMENT).
Kluczowa subtelność MC0005: jedyny no-rewrite to in-place VARCHAR widening w tej samej klasie
length-byte — docs liczą BAJTY, EF daje ZNAKI, charset nieznany, więc `safe` tylko gdy oba `chars*m`
po tej samej stronie granicy 255/256 dla każdego m∈{1..4} (worst-case utf8mb4). MariaDB celowo poza
zakresem (inna historia online-DDL) — `mariadb` spada do Unknown. Fix `Ops.MentionsLockTimeout`:
MySQL używa `lock_wait_timeout`, który nie zawiera podciągu `lock_timeout` — inaczej MC0008 flagowałby
migrację stosującą własną poradę.

**Fixtures MySQL — 11 realnych migracji dotnet-ef (Pomelo 8.0.3).** Prefiks `My` (nie psuje asercji
izolacji `_Sql`). Kontrakt exact-set per migracja ujawnił realne zachowanie: `MyMakeWidgetCodeRequired`
daje `[MC0004, MC0007]`, bo Pomelo emituje `UPDATE` (NULL→default) przed `AlterColumn`. Zweryfikowane
w trakcie: annotacja Pomelo to `MySql:ValueGenerationStrategy` = `IdentityColumn` (R2); plain
`ValueGeneratedOnAdd` na nie-kluczowej kolumnie NIE emituje annotacji → fixture używa
`UseMySqlIdentityColumn`; typy kolumn to czyste `varchar(n)` bez sufiksu charset (R6). Gotcha:
`dotnet ef migrations remove --force` cofnął snapshot, ale nie skasował plików (lock OneDrive) i przy
okazji wywalił sąsiednią migrację — łańcuch trzeba było przebudować od zera.

**Split-layout CLI.** `ToolRunner.ResolveContextType`, gdy nie znajdzie kontekstu w targecie,
przeszukuje assembly referencowane — przez TEN SAM ALC (kontekst z innego load context zawiódłby
reference-equality check w `DiscoverMigrationTypes` i dałby ciche „no migrations"). `UnifiedWithHost`
teraz internal static. Nowa para fixture SplitFixtures.Domain (deklaruje kontekst, bez providera) +
SplitFixtures.Migrations (Npgsql, MigrationsAssembly). Domyka jedyny scenariusz split-layout, którego
CLI dotąd nie obsługiwał (Testing miało to od P0 przez `o.MigrationsAssembly`).

**Auto-detekcja providera.** `ProviderDetector` (public): brak providera → wykryj z
`GetReferencedAssemblies` (Npgsql→PG16, SqlServer→2022, Pomelo→MySql8) + nota z założoną wersją.
0 matchy → null; **≥2 matche → null (ambiguous, nigdy nie zgadujemy)** — to też mrozi wszystkie
testy bez providera na wspólnym Fixtures (referencuje 3 providerów). `IsUnconfigured` odróżnia „nie
ustawiono" (pusty Unknown) od jawnego `Unknown()`/`"oracle"`. Nota płynie przez `AnalysisOptions.Notes`
(silnik dokleja PRZED notą unknown-provider). Wykrycie przed Build/Load, bo `ActiveProvider` musi być
ustawiony na czas materializacji annotacji (MC0014).

Świadomie NIE zamknięte: 3 checki MySQL/MariaDB-only ze strong_migrations nie zostały indywidualnie
re-benchmarkowane wobec nowego profilu (modelowanego z docs MySQL, nie z listy strong_migrations);
MariaDB; MC0012/MC0015 na MySQL (brak zweryfikowanego faktu).

## Wydanie 0.4.0: restore, .NET 11 / EF Core 11, nowa nazwa repo (2026-12-20)

**Restore padał na SDK 11.0.101** dla każdego projektu z celem net10.0: NuGet audytuje zależności
przechodnie, gdy którykolwiek framework projektu to net10.0 lub wyższy, a `TreatWarningsAsErrors`
zamienia NU1902/NU1903 w błąd. Dwie przyczyny:
- `Microsoft.Build.Tasks.Git` 8.0.0 (przechodnio z `Microsoft.SourceLink.GitHub` 8.0.0) ma lukę bez
  poprawionej wersji 8.x. Referencja do pakietu zniknęła: SDK od .NET 8 ma SourceLink dla GitHuba
  wbudowany i włączony domyślnie (`PublishRepositoryUrl` zostaje).
- Fixture EF 10 ciągnął podatne `System.Security.Cryptography.Xml`/`Pkcs`. Npgsql EF 10.0.4 i EF Design
  10.0.16 nie mają ich w grafie, więc przypięcie zniknęło. Migracje EF 10.0.0 zostały bez regeneracji
  i nadal się analizują.

Testowe projekty net8.0 audytują tylko zależności bezpośrednie, więc restore przechodził, ale
`dotnet list package --vulnerable --include-transitive` pokazywał podatne pakiety w `Fixtures`.
Decyzja: providery EF 8 w fixture do 8.0.34 (SqlServer, Design) i 8.0.11 (Npgsql) plus jawny
`MySqlConnector` 2.6.1, bo Pomelo 8.0.3 to ostatnie wydanie 8.x i trzyma 2.3.5 (GHSA-473q-m89c-ghf8).
Pakiet Core nadal deklaruje dolną granicę EF Core 8.0.10. Koszt: `Testing.Tests` rozwiązuje teraz EF Core
8.0.34 (na 8.0.10 działa już tylko `Core.Tests`), a testy narzędzia na EF 8 idą przez przekierowanie
niezależne od wersji (narzędzie ma 8.0.10, fixture 8.0.34) — przypadek identycznych wersji nie jest już
testowany.

**.NET 11 / EF Core 11.** Narzędzie dostało build net11.0 i `RollForward=LatestMajor` (ADR-002,
§ ALC vs EF Core 11 and runtime selection). Pod `Major` build net10.0 startował na runtime 10 i nie
ładował celu net11 (kod 2). Nowe przypięcia: fixture `FixturesEf11` (migracje z `dotnet-ef` 11.0.1
zainstalowanego do katalogu tymczasowego, nie globalnie), `Ef11TargetTests` na każdym hoście,
`RuntimeSelectionTests` (buildy net8.0 i net10.0 narzędzia uruchamiane jako procesy na celu net11;
pod `Major` padały kodem 2) oraz osobny projekt `MigrationGuard.Testing.Ef11.Tests` (tryb w procesie;
providery EF 8 z `Fixtures` nie mieszczą się w jednym grafie z EF 11). Gotcha: EF 11 nazywa klasy
migracji `_<id>_<Nazwa>`; identyfikator nadal pochodzi z `[Migration]`. Gotcha 2: Npgsql 11.0.0 obok
Design 11.0.1 daje dwie wersje EF Core i CS1705 w procesie — fixture referuje Relational 11.0.1 jawnie.
Podpowiedź przy zbyt starym runtime zaleca instalację runtime'u, nie reinstalację narzędzia.

**Polityka frameworków** (decyzja usera): Core, Testing i build net8.0 narzędzia zostają na net8.0,
dolna granica EF Core 8.0.10; net8.0 porzucamy dopiero decyzją, np. gdy SDK zacznie zgłaszać
NETSDK1138.

**Nowa nazwa repo** `Mefju08/Migration-Guard`: metadane pakietów, `RuleDocs.RepositoryUrl` (diagnostyki
i SARIF), README, komentarz polityki Trusted Publishing w `release.yml`. Pakiety 0.1.0–0.3.0 mają stary
adres i działają dzięki przekierowaniu 301 — pod kontem `Mefju08` nie zakładać repo `Migration-Analyzer`.
Przed tagiem `v0.4.0` polityka Trusted Publishing na nuget.org musi wskazywać nową nazwę.

## Wydanie 0.5.0: baseline względem gita, własne reguły, cichsze MC0010 (2026-12-21)

**`--baseline-ref <ref>` w CLI** (ADR-004). Nowa migracja to taka, której identyfikatora nie ma w żadnym
atrybucie `[Migration("…")]` w plikach `.cs` drzewa refu. Zachowanie gita sprawdzone na prawdziwym
repozytorium (git 2.56.1), zanim powstał kod. Trzy rzeczy wyszły inaczej, niż zakładał plan:
- `git grep -I` pomija pliki oznaczone w `.gitattributes` jako `-diff`, co jest częste dla
  `*.Designer.cs`, więc narzędzie używa `-a`.
- `git rev-parse --verify --quiet '^HEAD^{commit}'` kończy się kodem 0 i wypisuje `^<sha>`, więc wynik
  musi być dokładnie jednym identyfikatorem obiektu.
- `Process.Start("git")` na Windows uruchamia `git.exe` leżący w bieżącym katalogu, czyli w analizowanym
  checkoucie. Narzędzie szuka gita tylko w bezwzględnych wpisach `PATH`.

Klon częściowy: `git grep` sam dociągałby pliki z serwera; decyzja usera: zablokować
(`GIT_NO_LAZY_FETCH=1`), kod 2.

**`o.AddRule(...)`** dokłada reguły projektu do zestawu wbudowanego w `MigrationCheck`. Prostuje to zdanie
z wpisu o README („`MigrationCheck.Assert` always uses the built-in set, so custom rules mean composing
`MigrationLoader` + `MigrationAnalyzer` yourself”): składanie silnika ręcznie jest już tylko wariantem.
Identyfikatory `MC` + cztery cyfry są zarezerwowane, żeby nowa reguła wbudowana nie zderzyła się z regułą
użytkownika. Reguły jadą przez publiczne `MigrationGuardConfiguration.Rules`, bo pakiet Testing nie widzi
typów wewnętrznych Core. Do publicznego API doszły dwa człony i żaden nowy typ.

**MC0010: jedno znalezisko na migrację**, z liczbą operacji, i bez operacji złożonych wyłącznie z
instrukcji, które zaleca samo narzędzie (MC0003, MC0008, MC0018). Decyzja usera: `SET lock_timeout` jest
pomijane tylko wtedy, gdy po wartości nic już nie ma, bo T-SQL nie wymaga średnika, a `SET` w MySQL
przyjmuje listę — dopasowanie samego początku ukryłoby np. `UPDATE`. SPEC §8 poprawiony.
**Uwaga do notatki wydania:** kto podniósł MC0010 do Error, przestaje dostawać błąd za te instrukcje.

## Wydanie 0.6.0: plik i linia, mniej fałszywych alarmów, atestacje paczek (2026-12-22)

Plan i dzienniki etapów: `docs/plans/release-0-6-0/`. Zmiany łamiące i kroki po aktualizacji: `docs/releases/v0.6.0.md`.
Od tego wydania nota leży w repo, bo workflow wydania wkleja ją do szkicu GitHub Release, a bez niej przerywa
wydanie przed budowaniem.

**Plik i linia znaleziska.** Mechanizm, zapasowa linia i wyniki prób wgrania SARIF do GitHuba są w ADR-005. SARIF z
wersji do 0.5.0 nigdy nie dawał adnotacji, które obiecywało README, bo GitHub odrzucał cały plik.

**Indeksy bez blokady.** MC0003 i MC0018 czytają adnotacje providera; warunki i sprawdzone wersje Npgsql są na
stronach tych reguł. Prostuje to wcześniejsze założenie, że model EF nie zna indeksu współbieżnego.

**Migracja bez `Down`** daje pustą listę operacji zamiast wyjątku. Każdy inny wyjątek nadal przerywa analizę (ADR-002).

**Pusty powód w `[SafeToRun]`** niczego nie wycisza. Sprawdza to silnik, a nie konstruktor atrybutu, bo wyjątek z
refleksji nie miałby nazwy migracji.

**Linia `Coverage:`** mówi „rules ran on”, a nie „checked”, bo nie dla każdej operacji istnieje reguła.

**Wydanie z tagu** ma cztery zadania: budowanie, atestacje, nuget.org i szkic GitHub Release. Atestacje są osobno, bo
polityka Trusted Publishing ufa każdemu zadaniu workflow, a kod uruchamiany przy budowaniu nie może dostać tokenu
OIDC. nuget.org dopisuje do paczek swój podpis i zmienia ich hash, więc atestacje da się sprawdzić tylko na plikach
z GitHub Release. Nowa paczka wymaga wpisu w `.github/scripts/create-sboms.sh` i własnego kroku atestacji SBOM.

**Polityka wersji** jest w README („Versioning and support”), zgłaszanie podatności w `SECURITY.md`.

## Wydanie 0.7.0: reguły oparte na pomiarach (2026-12-22)

Plan i dzienniki etapów: `docs/plans/evidence/` (e1–e7) i `docs/plans/corpus-fixes/`. Zmiany łamiące i kroki po aktualizacji:
`docs/releases/v0.7.0.md`. Zasady dowodów i poziomów: ADR-006, wyniki: `docs/evidence/lock-matrix.md`.

**Pomiar przed dokumentacją.** Dokumentacja mówi, jaką blokadę bierze polecenie, ale nie mówi, co na danej wersji robi SQL wygenerowany
przez EF Core. Gdy pomiar przeczy dokumentacji albo planowi, reguła opisuje pomiar.

**Edycja SQL Server jest w konfiguracji**, bo migracja jej nie zdradza. Bez klucza `edition` narzędzie niczego nie zakłada, a rada
opisuje obie możliwości.

**Rada MC0001 mówi o wartości domyślnej.** Dosłowne „przestań używać kolumny i wdróż” psuło wdrożenie, gdy kolumna była wymagana i nie
miała wartości domyślnej w bazie. Rozpoznanie takiej migracji przez osobną regułę to dalszy etap.

**Z README zniknęła sekcja o zgodności ze `strong_migrations`**, bo README opisuje to narzędzie i jego dowody, a nie zestawia go z innymi.
Zostało zdanie o pierwowzorze, a sekcja „Limits” mówi, czego narzędzie nie robi. Samo zestawienie jest wyżej w tych notatkach.

**Czego nie zmierzono:** MariaDB, Azure SQL, zmiany collation i surowego SQL użytkownika.

## Wydanie 0.8.0: reguły sprawdzone na prawdziwych projektach (2026-12-23)

Plan i dzienniki etapów: `docs/plans/evidence/` (c1–c5) i `docs/plans/release-context/` (r1 i r2, raporty dla CI). Zmiany łamiące i
kroki po aktualizacji: `docs/releases/v0.8.0.md`. Wyniki: `docs/evidence/corpus-report.md`, próbka dla człowieka:
`docs/evidence/verdict-sample.md`.

**Poziom podnosi się dopiero z liczbami.** Sześć par reguły i bazy przeszło na Error, bo korpus nie ma dla nich ani jednego zgłoszenia
fałszywego albo niepewnego. `SeveritiesAgainstCorpusTests` nie pozwala podnieść poziomu ręcznie.

**Reguły znają historię kolumny.** Migracja z gałęzi scalonej później często powtarza zmianę, którą baza już ma. Dlatego migracje z baseline
są czytane, choć nie są oceniane (ADR-002).

**Ograniczenia liczb są przy liczbach**, w README i w nocie: publiczne projekty wybrane celowo, oba odczyty modelu językowego, reguły
poprawione na tych samych projektach. Dopóki człowiek nie obejrzy próbki, raport mówi, że oceniał tylko model.
