# ADR-002 — Loading the user's migrations assembly out-of-process

- **Status**: Accepted
- **Date**: 2026-07-16
- **Phase**: 0 (spike / decision gate)
- **Related**: ADR-001 (analysis layer — semantic model, not Roslyn/SQL), ADR-005 (the loader now runs `Up` itself
  instead of reading `UpOperations`), SPEC §2, §7 (Phase 0), §9

## Context

MigrationGuard has two consumption modes (SPEC §1):

1. **`MigrationGuard.Testing`** — runs inside the user's own test process. The migrations
   assembly and its exact EF Core version are already loaded. No custom loading. This is the
   guaranteed path.
2. **`migration-check`** (the global Tool) — a standalone process that must load the
   user's *compiled* migrations assembly, which it does not reference at build time and whose
   EF Core version it does not control.

Phase 0 exists to answer one question before any engine code is written:

> Can a host process reliably load an arbitrary compiled migrations assembly via
> `AssemblyLoadContext`, instantiate `Migration` subclasses, and read `UpOperations` **as the
> host's own `MigrationOperation` types**, so that the analysis (`op is AddColumnOperation`)
> works — and how does it behave when the target's EF Core version differs from the host's?

If this is fragile, the Tool ships later and Testing becomes the only v1 entry point (SPEC §7 gate).

### Why a custom loader is needed at all

The target's build output (`TargetApp.deps.json`) lists EF Core and the provider as
`"type": "package"` — they are ordinary NuGet packages copied next to the DLL, **not** part of
the `Microsoft.NETCore.App` shared framework:

```json
"Microsoft.EntityFrameworkCore.Relational/8.0.10": { "type": "package", ... }
```

So the runtime will not find them on its own; the host must resolve them from the target's
`deps.json`. That is exactly what `AssemblyDependencyResolver` does. The BCL (`System.*`) *is*
in the shared framework and unifies automatically — no version concern there.

### The type-identity problem (the crux)

`Migration.UpOperations` is built lazily: reading the property runs the migration's `Up(MigrationBuilder)`
IL, which constructs `MigrationOperation` objects. For the engine to analyze them, those objects
must be the **host's** `Microsoft.EntityFrameworkCore.Migrations.Operations.*` types. If EF Core is
loaded a second time inside an isolated context, the target produces *different* `Type` instances and
every `op is AddColumnOperation` check in the host returns `false` — the whole approach collapses.

Therefore the EF Core contract assemblies must be **unified** with the host, while the target's own
assembly and its private, provider-specific dependencies (e.g. Npgsql) are **isolated**.

## What was spiked

Throwaway console projects (session scratchpad, not committed):

| Project | TFM | EF Core | Purpose |
|---|---|---|---|
| `target`  | net8.0 | Npgsql EF **8.0.10** | user app + 2 real `dotnet ef` migrations (PostgreSQL) |
| `target9` | net8.0 | Npgsql EF **9.0.11** | same model, migrations compiled against a newer EF Core |
| `host`    | net8.0 | EF Relational **8.0.10** | loader; references *only* EF Core Relational, exactly like `MigrationGuard.Core` will |

The `target` migrations contain the operations the engine cares about: `CreateTable`, `CreateIndex`,
`AddColumn`, `DropColumn`, `DropIndex`, `DropTable`. Notably `InitialCreate.Up` references
`NpgsqlValueGenerationStrategy.IdentityByDefaultColumn` — an **Npgsql** type — so reading `UpOperations`
genuinely forces the provider assembly to load.

### The loader

```csharp
internal sealed class MigrationsLoadContext : AssemblyLoadContext
{
    private static readonly HashSet<string> UnifiedWithHost = new(StringComparer.OrdinalIgnoreCase)
    {
        "Microsoft.EntityFrameworkCore",
        "Microsoft.EntityFrameworkCore.Relational",
        "Microsoft.EntityFrameworkCore.Abstractions",
    };

    private readonly AssemblyDependencyResolver _resolver;

    public MigrationsLoadContext(string targetAssemblyPath)
        : base("MigrationsLoadContext", isCollectible: false)
        => _resolver = new AssemblyDependencyResolver(targetAssemblyPath);

    protected override Assembly? Load(AssemblyName name)
    {
        // Redirect EF Core contract assemblies to the host's copy, IGNORING the requested
        // version -> single type identity across host and target even when the target was
        // compiled against a newer EF Core.
        if (name.Name is not null && UnifiedWithHost.Contains(name.Name))
            return Default.LoadFromAssemblyName(new AssemblyName(name.Name));

        // Everything private to the target (its own dll, Npgsql, ...) is isolated and located
        // from the target's deps.json.
        string? path = _resolver.ResolveAssemblyToPath(name);
        return path is not null ? LoadFromAssemblyPath(path) : null; // else defer to shared framework
    }
}
```

Usage: `alc.LoadFromAssemblyPath(targetDll)` → find non-abstract subclasses of the host's `Migration`
type → `Activator.CreateInstance` → set `ActiveProvider` → read `UpOperations` / `DownOperations`.

## Findings (tested)

### 1. Matched versions (host EF 8.0.10, target EF 8.0.10) — works cleanly

Both migrations found via the host's `Migration` type; all operations read successfully. Every
operation reports `host-type-identity=True` and its runtime type resolves to the **host's**
`Microsoft.EntityFrameworkCore.Relational.dll`, not the target's copy. Example (verbatim):

```
# TargetApp.Migrations.AddDescriptionAndRatingIndex
  Up (2):
    - AddColumnOperation(table=Blogs, name=Description, nullable=True)  [host-type-identity=True]
    - CreateIndexOperation(table=Posts, name=IX_Posts_Rating)          [host-type-identity=True]
```

**Conclusion:** the semantic-model approach is sound. `op is AddColumnOperation` against the host's
types works, and the Npgsql provider loaded transparently from the target's `deps.json`.

### 2. Reading `UpOperations` needs the provider assembly, but **not** a database

`InitialCreate.Up` references an Npgsql enum. `AssemblyDependencyResolver` located
`Npgsql.EntityFrameworkCore.PostgreSQL.dll` (+ `Npgsql.dll`) from the target's `deps.json` and loaded
them into the isolated context; they interoperated with the unified host EF Core with no database
connection. `ActiveProvider` is only a string; no provider services are resolved to read the model.

### 3. Version mismatch, version-EXACT unification (host EF 8, target EF 9) — hard failure

The first loader variant returned `null` for the EF Core names (defer to Default, which binds
version-exact and never downgrades). Result:

```
SPIKE RESULT: FAILURE — System.Reflection.ReflectionTypeLoadException
Could not load file or assembly 'Microsoft.EntityFrameworkCore, Version=9.0.11.0 ...'.
```

The failure is at `GetTypes()` — resolving the migration's `Migration` base type. The host has 8.0.10;
the target references 9.0.11.0; the default binder will not substitute a lower version. **A newer target
against version-exact unification fails deterministically and loudly.**

### 4. Version mismatch, version-AGNOSTIC redirect (host EF 8, target EF 9) — works

Redirecting the EF Core contract assemblies to the host's copy by *simple name* (dropping the version,
the `Load` shown above) makes the EF 9-compiled migration run against the host's EF 8 Relational and
produce host-typed operations:

```
# TargetApp.Migrations.InitialCreate   (compiled against EF Core 9.0.11)
  Up (4):
    - CreateTableOperation(name=Blogs, columns=4)             [host-type-identity=True]
    - CreateIndexOperation(table=Posts, name=IX_Posts_Rating) [host-type-identity=True]
  ...
SPIKE RESULT: SUCCESS
```

Npgsql **9.0.4** loaded in the isolated context, and its own reference to EF Core was redirected to the
host's EF 8 as well. The matched EF 8 case still passes with the same loader (no regression).

This works because the `MigrationOperation` / `MigrationBuilder` surface used by generated migrations
(`CreateTable`, `AddColumn`, `CreateIndex`, `DropColumn`, …) has been stable across EF Core major
versions. That is an empirical property, not a guarantee — see residual risk below.

## Residual risks (reasoned, not separately spiked)

- **Target uses an EF Core API newer than the host's bundled version.** Forcing the target's IL onto a
  lower assembly version is standard .NET behaviour: a call to a member absent in the loaded version
  throws `MissingMethodException` / `MissingFieldException` at the moment `UpOperations` is read. Generated
  migrations rarely touch bleeding-edge `MigrationBuilder` APIs, so this is narrow — but real. The tool
  must catch it per-migration and report "could not analyze" rather than crash or silently pass.
- **Host newer than target (tool bundles a recent EF Core, user on older).** Expected to work by EF Core's
  backward compatibility and by the same version-agnostic redirect; not separately spiked. This is the
  safer direction and the recommended posture (bundle a recent EF Core, redirect versions).
  *Partly answered since — see Field validation below: an EF-8-compiled engine ran against a host on
  EF 10 with no API breakage, which is the same stability this bullet assumes (though via NuGet
  unification, not the ALC redirect).*
- **Strong-named identity.** EF Core assemblies are strong-named; redirect-by-simple-name deliberately
  ignores the public-key-token/version. Acceptable here because the host controls which copy wins.
- **A future, more robust option** (not needed for v1, noted for Phase 4): instead of unifying EF Core to
  the *host's* version, load the *target's* EF Core from its `deps.json` into the isolated context **and**
  load `MigrationGuard.Core` into that same context, so the engine binds to the target's exact EF Core
  version and no cross-version redirect is ever required. More moving parts; revisit only if the redirect
  approach produces `MissingMethodException` reports in the field.

## Field validation (2026-07-17, real project)

`MigrationGuard.Testing` 0.1.0 was consumed by a production service (**net10.0**, **EF Core 10.0.8**,
Npgsql) — i.e. the host's EF Core is **two majors newer** than the 8.0.10 this library compiles against.

Result: restore, compile **and runtime** all succeeded. NuGet unified EF Core to the host's 10.0.8, our
EF-8-compiled `MigrationGuard.Core` bound to it, and all 5 of that project's real migrations were read
(`0 not analyzed`) in ~0.5 s with no database. It correctly reported two blocking index builds and, after
a `[SafeToRun]`, went green.

What this does and does not establish:

- ✅ The EF Core surface this project depends on (`Migration`, `ActiveProvider`, `UpOperations`,
  the `MigrationOperation` subtypes, `[DbContext]`/`[Migration]`) is **unchanged across EF Core 8 → 10**.
  That is the assumption the whole "semantic model" approach (ADR-001) rests on, now observed rather
  than argued — and it is the same stability the ALC redirect below depends on.
- ✅ A net8.0 package targeting EF 8 is consumable from a net10.0 / EF 10 app **through plain NuGet
  unification** — the Testing package needs none of the ALC machinery, which is why it is the guaranteed
  path (SPEC §1).
- ❌ It does **not** exercise the Tool's isolated `AssemblyLoadContext` against EF 10; that path still
  rests on the version-agnostic redirect spiked here with EF 8/9.
  *Closed since — see the next section.*

## ALC vs EF Core 10 (2026-07-17, committed fixture)

A dedicated fixture (`tests/MigrationGuard.FixturesEf10`: net10.0, EF Core 10.0.0, Npgsql 10.0.0) now
exercises the Tool's isolated ALC against a target **two majors newer** than the bundled EF 8.0.10.
Two findings, both pinned by `Ef10TargetTests` (which runs on both of the Tool's TFMs):

1. **The gate comes before EF**: a net8 process cannot load a net10-targeted assembly at all
   (`FileNotFoundException: System.Runtime, Version=10.0.0.0`) — the redirect never runs. The failure
   is safe (per-migration read fails → exit 2, never "clean"), but it means the *runtime major*, not
   the EF version, is the first compatibility boundary. **Consequence: `MigrationGuard.Tool`
   multi-targets `net8.0;net10.0`** (like `dotnet-ef`), so the tool host picks a runtime that can load
   the user's assembly.
   *Superseded 2026-12-20 — a build per runtime major alone breaks again with every new major; see
   § ALC vs EF Core 11 and runtime selection.*
2. **On a net10 host the redirect works EF 10 → EF 8**: Npgsql 10 resolves in the isolated context, the
   EF trio redirects to the host's 8.0.10, and both fixture migrations analyze (`0 not analyzed`,
   MC0001 + MC0003 reported, exit 1). The `MigrationOperation` surface is unchanged across
   8 → 9 → 10, now verified at every hop the tool supports.

## ALC vs EF Core 11 and runtime selection (2026-12-20)

Observed with SDK 11.0.101 and runtimes 8.0.34, 10.0.16 and 11.0.1 installed, first in a scratch project,
then pinned by a committed fixture (`tests/MigrationGuard.FixturesEf11`: net11.0, EF Core 11.0.1,
Npgsql 11.0.0, migrations scaffolded by `dotnet-ef` 11.0.1).

1. **`net8.0;net10.0` with `RollForward=Major` fails on .NET 11 targets.** The tool host started the
   net10.0 build on runtime 10 (the newest matching major), which cannot load a net11 assembly
   (`System.Runtime, Version=11.0.0.0`) — exit 2. The same builds forced onto runtime 11
   (`DOTNET_ROLL_FORWARD=LatestMajor`) analyzed EF 8, EF 10 and EF 11 targets alike (`0 not analyzed`,
   exit 1). As with EF 10, the runtime major is the boundary, not EF.
2. **The redirect works EF 11 → EF 8.** On a net11 host Npgsql 11 resolves in the isolated context and the
   EF trio redirects to the bundled 8.0.10; the `MigrationOperation` surface is unchanged across
   8 → 11. EF 11 scaffolds migration classes named `_<id>_<Name>` with file-scoped namespaces; the id
   still comes from `[Migration]`, so reports are unaffected.
3. **The Testing package works in-process on EF Core 11**: a net11 test process unifies EF Core to 11.0.1
   and the EF-8-compiled engine reads the migrations. The fixture references
   `Microsoft.EntityFrameworkCore.Relational` 11.0.1 explicitly, because Npgsql 11.0.0 floors EF Core at
   11.0.0 while Design is 11.0.1, and mixed EF versions fail to compile in-process (CS1705).

**Consequence: the Tool ships `net8.0`, `net10.0` and `net11.0` builds with `RollForward=LatestMajor`.**
It runs on the newest installed runtime, so a target needs only its runtime installed, not a tool
release that knows its major. The cost is that the tool may run on a future runtime it was never tested
on; the fail-safe above (exit 2, never "clean") covers that, and the setting is one line to revert.
Two runtime rules apply unchanged: a release build never rolls forward onto a preview runtime, and a
user's `DOTNET_ROLL_FORWARD` takes precedence over the tool's runtimeconfig. Pinned by `Ef11TargetTests`
(per host TFM), `RuntimeSelectionTests` (the net8.0 and net10.0 builds launched as processes on a
net11 target) and `MigrationGuard.Testing.Ef11.Tests`.

**Framework policy.** `MigrationGuard.Core`, `MigrationGuard.Testing` and the Tool's `net8.0` build stay
on `net8.0` past its end of support, with EF Core 8.0.10 as the lower bound: the package version is a
floor, the same binaries work up to EF Core 11 (above), and raising it would cut off .NET 8 and 9
projects. `net8.0` is dropped only by an explicit decision — e.g. when the SDK starts reporting
NETSDK1138 for it, which `TreatWarningsAsErrors` turns into a build error.

## Assemblies that need ASP.NET Core (2026-12-22)

Found in the corpus of public projects: a web project with its migrations inside ended with exit 2. The tool asks for
`Microsoft.NETCore.App` alone, the output of a web project does not contain the ASP.NET Core assemblies, and one type
derived from `ControllerBase` is enough to make `Assembly.GetTypes` fail.

**The tool then runs itself again on both frameworks.** Before the analysis it follows the assembly references of the target
through the files next to it, reading metadata only. When one of them is in the newest installed ASP.NET Core and neither
next to the target nor, in that version, among the tool's own assemblies, it starts
`dotnet exec --roll-forward LatestMajor --runtimeconfig MigrationGuard.Tool.aspnetcore.runtimeconfig.json` with the same
arguments and returns its exit code; any code other than 0 and 1 becomes 2.

- *Why not name ASP.NET Core in the tool's own runtimeconfig:* the host refuses to start a tool whose framework is missing,
  so the tool would stop working on machines and images with the .NET runtime alone. Checked in `dotnet/runtime` 8.0 and
  10.0: other assemblies are analyzed as before.
- *Why not load the files from the framework directory:* the host picks the newer copy of an assembly that both frameworks
  or the tool have. Resolving by hand left the older one in use.
- *Why `LatestMajor` on the command line:* there it also covers the .NET version that ASP.NET Core itself asks for. With the
  setting in the file, ASP.NET Core 8 next to .NET 11 alone did not start. It also wins over the user's `DOTNET_ROLL_FORWARD`,
  so that one applies to the first process only.
- *Without an installed ASP.NET Core* the analysis stays in the first process. It passes when the assembly does not really
  need the framework, and otherwise ends with exit 2 and a hint that names both the runtime and a missing NuGet package,
  because `Microsoft.AspNetCore.*` and `Microsoft.Extensions.*` come as both.
- *The second process never starts a third one:* it sees ASP.NET Core among its own assemblies.

Pinned by `AspNetCoreTargetTests`. `MigrationGuard.Testing` is not affected: it runs in the test process, which has the
frameworks of the application.

## Exceptions from `Down` (2026-12-22)

Fourteen migrations of the corpus have a `Down` that throws `Exception` or `InvalidOperationException` to say that there is
no way back. Reading them used to fail, which took the analysis of `Up` away. An exception thrown by the code of the
migrations assembly itself now means the same as `NotSupportedException`: no way back. An exception born elsewhere still
surfaces, and so do `TypeLoadException`, `MissingMemberException`, `IOException`, `BadImageFormatException` and
`TypeInitializationException`, wherever they were thrown: this is how .NET reports what the loader could not find, and such
a migration must never read as clean.

## Skipped migrations as history (2026-12-23)

MC0004 and MC0005 compare a change with what the earlier migrations made of the column. A baselined migration used to reach
the engine without operations, so in the recommended pull request run (`--baseline-ref`) the rules knew no history and
reported a repeated `NOT NULL` that a run over all migrations did not. Now:

- **A skipped migration is read, but not judged.** Only its `Up` runs. When that fails, for whatever reason, the migration
  has no operations, the history before it counts as unknown, and the rules report as if there were none. The run, its exit
  code and its counts stay the same: a skipped migration still never causes exit 2.
- **The skipped ones come first,** also when a judged one has an earlier timestamp. The database has them already.
- **Cost:** 0.6 s more for 999 skipped migrations with 8 operations each (0.26 s before, 0.88 s after; median of four
  runs of the CLI). Models are read only for a column whose operation names no type.
- **An applied migration that was edited later** is read as it is now, although the database has the older version.
- **A migration that the release has** (`--release-ref`, ADR-007) is history in the same way. The release says exactly what the database
  has, so its migrations come first, and what the baseline skips but the release does not have keeps its place in the order.
- **One reading for everybody.** `LoadedMigrations` holds the operations and models of a run. History, MC0019 and the comparison with a
  release ask it, so no `Up` runs and no model is built twice.

`BaselineHistoryTests` compares the findings of a run over the whole history with those of runs that skip the first
migrations, for every number of them. With a baseline file there is no difference. With `--baseline-ref` or `--release-ref` on EF Core 9
the judged migrations share a transaction, so MC0003, MC0007 and MC0010 can say something else, by design (ADR-004).

## Decision

**The ALC loading path is viable, not fragile. Proceed to Phase 1.**

Concretely for v1:

1. **`MigrationGuard.Testing` is the guaranteed, primary entry point** (SPEC §1, §9.1). It needs none of
   this machinery — same process, same EF Core, type identity for free.
2. **The Tool (Phase 4) ships**, using this loader with **version-agnostic redirect** of the EF Core
   contract trio to its own bundled copy. It is best-effort by contract:
   - bundle a recent EF Core Relational and rely on the redirect;
   - wrap each migration's `UpOperations` read in try/catch; on `MissingMethodException` /
     `TypeLoadException` / `ReflectionTypeLoadException`, emit a diagnostic that the migration could not be
     analyzed and **fail safe** (surface it; never let an unanalyzable migration read as "clean") — exit
     code 2 (tool failure) as per SPEC §4;
   - document the compatibility contract in the Tool's README.
3. **The Core engine is identical in both modes** (SPEC §7). Nothing in Phases 1–3 depends on the Tool;
   the loader is isolated to `MigrationGuard.Tool`.
4. **The Tool picks the newest installed runtime** (added 2026-12-20): `net8.0`, `net10.0` and `net11.0`
   builds with `RollForward=LatestMajor`, so it can load a target built for any installed runtime
   (§ ALC vs EF Core 11 and runtime selection).
5. **The Tool runs itself again with ASP.NET Core when the target needs it** (added 2026-12-22), and does not depend on it
   otherwise (§ Assemblies that need ASP.NET Core).

## Consequences

- Phase 1 can start immediately; the engine consumes `IReadOnlyList<MigrationOperation>` from a
  `MigrationInfo`, indifferent to how the migration instance was produced.
- `MigrationGuard.Tool` carries a documented compatibility caveat and defensive load code; it is not on
  the critical path for the v1 Definition of Done except DoD §5 (which is explicitly gated on Phase 0).
- The loader lives entirely in the Tool. Core/Testing never reference `AssemblyLoadContext`.
