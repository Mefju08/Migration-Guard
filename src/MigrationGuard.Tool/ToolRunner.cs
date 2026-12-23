using System.Reflection;
using Microsoft.EntityFrameworkCore;
using MigrationGuard.Core;
using MigrationGuard.Core.Release;

namespace MigrationGuard.Tool;

/// <summary>
/// The Tool's analysis pipeline, decoupled from System.CommandLine so it is directly testable.
/// Exit codes (SPEC §4): 0 = clean, 1 = Error-severity violations, 2 = tool failure (bad args,
/// assembly/context load failure, or any migration that could not be analyzed — ADR-002 fail-safe).
/// </summary>
internal static class ToolRunner
{
    private const string ReleaseHint =
        "MC0001 and MC0002 assume that the running version still uses the object. To compare with that version, pass the tag or " +
        "commit it was built from: --release-ref <ref>.";

    /// <param name="analyzer">Overridable only so tests can exercise the failure path; defaults to the built-in rules.</param>
    public static int Run(RunOptions options, TextWriter output, TextWriter error, MigrationAnalyzer? analyzer = null)
    {
        error = new LogWriter(error);
        if (PrepareReports(options, error) is not { } reports)
            return 2;

        if (string.IsNullOrWhiteSpace(options.AssemblyPath))
            return Fail(error, "--assembly is required.");
        if (string.IsNullOrWhiteSpace(options.ContextName))
            return Fail(error, "--context is required.");

        if (ReportFormat.Find(options.Format) is not { } format)
            return Fail(error, $"unknown --format '{options.Format}' (expected {ReportFormat.Names}).");
        if (reports.Count > 0 && options.WriteBaselinePath is { Length: > 0 })
            return Fail(error, "--report cannot be combined with --write-baseline, which writes every migration id and exits.");

        foreach ((string name, string? gitRef) in new[] { ("--baseline-ref", options.BaselineRef), ("--release-ref", options.ReleaseRef) })
        {
            if (gitRef is null)
                continue;

            // An unset CI variable must not quietly turn into "no baseline" or "no release".
            if (string.IsNullOrWhiteSpace(gitRef))
                return Fail(error, $"{name} requires a non-empty git ref.");
            if (options.WriteBaselinePath is { Length: > 0 })
                return Fail(error, $"{name} cannot be combined with --write-baseline, which writes every migration id and exits.");
        }

        string assemblyPath = Path.GetFullPath(options.AssemblyPath);
        if (!File.Exists(assemblyPath))
            return Fail(error, $"assembly not found: {assemblyPath}");

        MigrationGuardConfiguration config;
        try
        {
            config = options.ConfigPath is { Length: > 0 } configPath
                ? ConfigLoader.Load(configPath)
                : new MigrationGuardConfiguration();
        }
        catch (Exception ex)
        {
            return Fail(error, ex.Message);
        }

        Assembly targetAssembly;
        MigrationsLoadContext loadContext;
        try
        {
            loadContext = new MigrationsLoadContext(assemblyPath);
            targetAssembly = loadContext.LoadFromAssemblyPath(assemblyPath);
        }
        catch (Exception ex)
        {
            return Fail(error, $"failed to load assembly: {ex.Message}");
        }

        // Nothing is configured without --config, or with a config that omitted the provider. Done before the
        // per-migration Read below, so that ActiveProvider in a migration is the one of the deployment. An
        // unsupported provider string in the config resolves to a *named* Unknown and is left alone.
        string? detectionNote = null;
        ProviderProfile? configured = ProviderDetector.IsUnconfigured(config.Provider) ? null : config.Provider;
        if (ProviderDetector.Resolve(configured, targetAssembly) is { } detection)
        {
            config = config.WithProvider(detection.Provider);
            detectionNote = detection.Note;
        }

        Type? contextType = ResolveContextType(targetAssembly, loadContext, options.ContextName!, out Exception? typeLoadFailure);
        if (contextType is null)
        {
            // Without the hint this reads as a typo in --context, when the real cause can be the
            // context type failing to load because its dependencies are not next to the assembly.
            string notFound = $"DbContext '{options.ContextName}' not found in {Path.GetFileName(assemblyPath)}.";
            if (typeLoadFailure is not null)
                notFound += $" Some types in the assembly failed to load: {typeLoadFailure.Message}";
            return Fail(error, WithHint(notFound, typeLoadFailure));
        }

        IReadOnlyList<Type> migrationTypes;
        try
        {
            migrationTypes = MigrationLoader.DiscoverMigrationTypes(targetAssembly, contextType);
        }
        catch (Exception ex)
        {
            return Fail(error, WithHint($"failed to enumerate migrations: {ex.Message}", ex));
        }

        // Zero migrations is a misconfiguration until proven otherwise — reporting it as "clean"
        // would be the silent-green trap (the migrations usually live in a different assembly).
        if (migrationTypes.Count == 0)
            return Fail(error,
                $"no migrations found for DbContext '{options.ContextName}' in {Path.GetFileName(assemblyPath)}. " +
                "Point --assembly at the assembly EF Core generates migrations into — when they are split " +
                "from the context (MigrationsAssembly(...) in the provider configuration), that is the " +
                "migrations project's output, not the context's.");

        if (options.WriteBaselinePath is { Length: > 0 } baselineOut)
        {
            try
            {
                IReadOnlyList<string> ids = MigrationLoader.DiscoverMigrationIds(targetAssembly, contextType);
                File.WriteAllText(Path.GetFullPath(baselineOut), BaselineWriter.Render(ids));
                output.WriteLine(LogWriter.Escape($"wrote {ids.Count} migration id(s) to {baselineOut}", output.Encoding));
                return 0;
            }
            catch (Exception ex)
            {
                return Fail(error, $"failed to write baseline to {baselineOut}: {ex.Message}");
            }
        }

        var baseline = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        List<string> notes = detectionNote is null ? [] : [detectionNote];
        ReleasedMigrations? released = null;
        try
        {
            if (config.BaselinePath is { Length: > 0 } baselinePath)
                baseline.UnionWith(BaselineLoader.Load(ResolveBaselinePath(baselinePath, assemblyPath)));

            if (options.BaselineRef is { } baselineRef)
            {
                GitBaseline fromRef = GitBaseline.Read(baselineRef, options.WorkingDirectory, options.GitSearchPath);
                baseline.UnionWith(fromRef.MigrationIds);
                int present = migrationTypes.Count(type => fromRef.MigrationIds.Contains(MigrationLoader.MigrationIdOf(type)));
                notes.Add($"{present} migration(s) present on {baselineRef} ({fromRef.ShortSha}) were skipped (--baseline-ref).");
            }

            if (options.ReleaseRef is { } releaseRef)
            {
                var repository = new GitRepository(options.WorkingDirectory, options.GitSearchPath, "--release-ref");
                released = ReleasedMigrations.Read(
                    repository.Resolve(releaseRef), contextType.Name, [.. migrationTypes.Select(MigrationLoader.MigrationIdOf)]);
            }
        }
        catch (Exception ex)
        {
            return Fail(error, ex.Message);
        }

        LoadedMigrations loaded = LoadedMigrations.Read(migrationTypes, config.Provider.ActiveProvider, baseline, released?.Ids);
        string[] failures =
        [
            .. loaded.Failures.Select(failure => $"{failure.Migration.FullName}: {failure.Error.GetType().Name}: {failure.Error.Message}"),
        ];
        string? failureHint = loaded.Failures.Select(failure => DescribeMissingDependency(failure.Error)).FirstOrDefault(hint => hint is not null);

        var models = new ReleaseModelLoadContext(loadContext);
        ReleaseContext? release = null;
        if (released is not null)
        {
            try
            {
                release = ReleaseContext.Create(
                    options.ReleaseRef!,
                    released,
                    config.Provider,
                    migrationTypes,
                    loaded,
                    baseline,
                    type => models.Read(type.FullName!),
                    options.SourceSearchTimeout);
            }
            catch (Exception ex)
            {
                return Fail(error, ex.Message);
            }
        }

        AnalysisResult result;
        try
        {
            ColumnsLeftBehind? leftBehind = ColumnsLeftBehind.Find(
                config,
                contextType,
                targetAssembly,
                migrationTypes,
                loaded,
                baseline,
                released?.Ids,
                type => models.Read(type.FullName!));
            result = (analyzer ?? MigrationAnalyzer.CreateDefault())
                .Analyze(
                    loaded.Migrations,
                    config.CreateContext().With(release, leftBehind),
                    // What the ref does not have is what this change deploys.
                    config.CreateOptions(baseline, notes, deployedTogether: options.BaselineRef is not null));
            if (release is null && result.Diagnostics.Any(d => d.RuleId is RuleIds.MC0001 or RuleIds.MC0002))
                result = result with { Notes = [.. result.Notes, ReleaseHint] };
            result = new RepositoryPaths(options.WorkingDirectory).Map(result);

            ReportFormat.Write(format, output, result, failures, options.UseColor);
            if (format == "sarif")
                SarifReport.WriteSideChannel(error, result, failures);
            else if (reports.Has("sarif") && SarifReport.MissingFilesWarning(result) is { } warning)
                error.WriteLine($"warning: {warning}");
            // The output is a page for a file, so the log would not say why the run failed.
            if (format == "markdown")
                foreach (string failure in failures)
                    error.WriteLine($"could not analyze: {failure}");
        }
        catch (Exception ex)
        {
            // A rule must never take the process down with an unhandled exception — that would bypass
            // the documented 0/1/2 exit codes and could read as anything to CI. Fail safe instead (ADR-002).
            return Fail(error, $"analysis failed: {ex.GetType().Name}: {ex.Message}");
        }

        if (failures.Length > 0)
        {
            if (failureHint is not null)
                error.WriteLine($"migration-check hint: {failureHint}");
            if (reports.Count > 0)
                error.WriteLine("migration-check: no --report file was written, because the analysis is incomplete.");
            return 2; // could not fully analyze — never report an unanalyzable migration as clean
        }

        try
        {
            reports.Write(result);
        }
        catch (Exception ex)
        {
            return Fail(error, $"failed to write a report: {ex.Message}");
        }

        return result.HasErrors ? 1 : 0;
    }

    /// <summary>Checks <see cref="RunOptions.Reports"/> and removes the files of an earlier run, which must not outlive a
    /// failure of this one. Null when that is not possible; the reason is on the error output then.</summary>
    public static ReportFiles? PrepareReports(RunOptions options, TextWriter error)
    {
        try
        {
            ReportFiles reports = ReportFiles.Parse(options);
            reports.Delete();
            return reports;
        }
        catch (Exception ex)
        {
            Fail(error, ex.Message);
            return null;
        }
    }

    /// <summary>
    /// When the failure boils down to an assembly file that could not be found, turns it into
    /// actionable guidance — the raw "Could not load file or assembly 'X'" does not tell the user that
    /// a class library's build output simply has no NuGet dependencies in it. Returns null when the
    /// exception is not about a missing assembly.
    /// </summary>
    internal static string? DescribeMissingDependency(Exception ex)
    {
        string? fullName = ex switch
        {
            ReflectionTypeLoadException typeLoad => typeLoad.LoaderExceptions
                .OfType<FileNotFoundException>()
                .Select(loaderEx => loaderEx.FileName)
                .FirstOrDefault(name => name is not null),
            FileNotFoundException fileNotFound => fileNotFound.FileName,
            _ => null,
        };

        if (fullName is null)
            return null;

        string shortName = fullName.Split(',')[0].Trim();

        // A missing CORE framework assembly (never a NuGet package — always shipped with the runtime) is
        // not a stray dependency: the target assembly targets a newer .NET than the process the tool is
        // running on (see ADR-002 § ALC vs EF Core 10). The tool rolls forward to the newest installed
        // runtime (RollForward=LatestMajor), so installing a matching runtime is the whole fix.
        if (shortName is "System.Runtime" or "System.Private.CoreLib" or "mscorlib" or "netstandard")
            return $"the target assembly requires a newer .NET runtime than the tool is running on " +
                   $"('{fullName}'). Install a .NET runtime that matches the target's framework; " +
                   "the tool runs on the newest installed runtime.";

        string missingPackage =
            "A class library's build output has no NuGet dependencies in it — point --assembly at the application's " +
            "build output (or 'dotnet publish' output), or add " +
            "<CopyLocalLockFileAssemblies>true</CopyLocalLockFileAssemblies> to the migrations project.";

        // Both names belong to the shared framework of ASP.NET Core and to NuGet packages (ADR-002 § Assemblies that
        // need ASP.NET Core), so the name alone does not say which one is missing.
        if (shortName.StartsWith("Microsoft.AspNetCore.", StringComparison.Ordinal)
            || shortName.StartsWith("Microsoft.Extensions.", StringComparison.Ordinal))
            return $"'{fullName}' was not found next to the target assembly or in an installed ASP.NET Core. If the " +
                   "application runs on ASP.NET Core, install the ASP.NET Core Runtime of that version or a newer one; " +
                   $"the .NET SDK and the 'aspnet' container images have it. {missingPackage}";

        return $"'{shortName}' was not found next to the target assembly. {missingPackage}";
    }

    private static string WithHint(string message, Exception? ex)
    {
        string? hint = ex is null ? null : DescribeMissingDependency(ex);
        return hint is null ? message : $"{message}\nhint: {hint}";
    }

    /// <summary>
    /// Finds the DbContext in the target assembly; when it is not there, probes the assemblies the
    /// target references (loaded through the SAME <paramref name="loadContext"/> — a context loaded
    /// through a different context would fail <c>DiscoverMigrationTypes</c>' reference-equality check and
    /// silently yield "no migrations"). Handles the split layout where migrations reference a Domain
    /// assembly that declares the context.
    /// </summary>
    private static Type? ResolveContextType(
        Assembly assembly, MigrationsLoadContext loadContext, string name, out Exception? typeLoadFailure)
    {
        typeLoadFailure = null;

        // Capture a load failure only from the target assembly — that is the one the user pointed at, so
        // its failing types are a genuine hint. A failure while probing an unrelated referenced assembly
        // (chased only because --context was not found) would produce a misleading hint for what is
        // usually just a typo in the context name.
        Type? found = FindContextType(assembly, name, ref typeLoadFailure);
        if (found is not null)
            return found;

        foreach (AssemblyName reference in assembly.GetReferencedAssemblies())
        {
            if (reference.Name is null
                || reference.Name.StartsWith("System.", StringComparison.Ordinal)
                || reference.Name is "netstandard" or "mscorlib"
                || MigrationsLoadContext.UnifiedWithHost.Contains(reference.Name))
                continue;

            Assembly referenced;
            try
            {
                referenced = loadContext.LoadFromAssemblyName(reference);
            }
            catch
            {
                continue; // a missing/unloadable reference must not abort resolution
            }

            Exception? ignoredReferenceFailure = null;
            found = FindContextType(referenced, name, ref ignoredReferenceFailure);
            if (found is not null)
                return found;
        }

        return null;
    }

    private static Type? FindContextType(Assembly assembly, string name, ref Exception? typeLoadFailure)
    {
        Type[] types;
        try
        {
            types = assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException ex)
        {
            typeLoadFailure ??= ex;
            types = ex.Types.Where(t => t is not null).ToArray()!;
        }

        bool IsContext(Type t) => !t.IsAbstract && typeof(DbContext).IsAssignableFrom(t);

        return types.FirstOrDefault(t => IsContext(t) && t.FullName == name)
            ?? types.FirstOrDefault(t => IsContext(t) && t.Name == name);
    }

    private static string ResolveBaselinePath(string baselinePath, string assemblyPath)
    {
        if (Path.IsPathRooted(baselinePath) || File.Exists(baselinePath))
            return baselinePath;

        string? assemblyDir = Path.GetDirectoryName(assemblyPath);
        string candidate = assemblyDir is null ? baselinePath : Path.Combine(assemblyDir, baselinePath);
        return File.Exists(candidate) ? candidate : baselinePath;
    }

    private static int Fail(TextWriter error, string message)
    {
        error.WriteLine($"migration-check error: {message}");
        return 2;
    }
}
