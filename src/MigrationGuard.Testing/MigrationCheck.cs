using System.Reflection;
using System.Runtime.ExceptionServices;
using Microsoft.EntityFrameworkCore;
using MigrationGuard.Core;
using MigrationGuard.Core.Release;

namespace MigrationGuard.Testing;

/// <summary>
/// Test-assertion entry point (SPEC §4, ADR-003). Resolves the migrations from the context's
/// assembly, runs the engine, and throws a <see cref="MigrationGuardException"/> with the full report
/// when any rule fires at Error severity, or when the comparison with <see cref="MigrationGuardOptions.ReleaseRef"/>
/// leaves a doubt.
/// </summary>
public static class MigrationCheck
{
    /// <summary>
    /// Assert with default options. The provider is auto-detected from the migrations assembly's
    /// references (Npgsql, SQL Server, or Pomelo, Microting or Oracle for MySQL) unless you configure one via the overload; if it cannot
    /// be detected (ambiguous or absent), only provider-agnostic rules run.
    /// </summary>
    public static void Assert<TContext>() where TContext : DbContext =>
        Assert<TContext>(static _ => { });

    /// <summary>Assert with configured options, e.g. provider, large tables, baseline, severities.</summary>
    /// <exception cref="MigrationGuardException">A rule fired at Error severity, or a finding is a Warning only because of the
    /// comparison with the release (<see cref="ReleaseVerdict.Unconfirmed"/>) and the severity of its rule was not lowered; the
    /// message is the full report.</exception>
    /// <exception cref="FileNotFoundException">A baseline path was configured but no such file exists.</exception>
    public static void Assert<TContext>(Action<MigrationGuardOptions> configure) where TContext : DbContext =>
        Assert<TContext>(configure, AppContext.BaseDirectory);

    /// <param name="directory">Any directory of the repository with the release.</param>
    internal static void Assert<TContext>(Action<MigrationGuardOptions> configure, string directory) where TContext : DbContext
    {
        (AnalysisResult result, MigrationGuardOptions options) = Run<TContext>(configure, directory);

        IReadOnlyDictionary<string, Severity> severities = options.Build().SeverityOverrides;
        Diagnostic? doubt = result.Diagnostics.FirstOrDefault(d =>
            d.Release == ReleaseVerdict.Unconfirmed
            && severities.GetValueOrDefault(d.RuleId, Severity.Error) == Severity.Error);
        if (doubt is not null)
            result = result with
            {
                Notes =
                [
                    .. result.Notes,
                    "a Warning from the comparison with the release fails the test too, because a passing test would not show it. " +
                    $"To let such warnings pass, lower the severity of their rule, e.g. o.Severity(\"{doubt.RuleId}\", Severity.Warning).",
                ],
            };

        string report = DiagnosticFormatter.FormatReport(result);
        options.Report?.Invoke(report);
        if (result.HasErrors || doubt is not null)
            throw new MigrationGuardException(result.Diagnostics, report);
    }

    /// <summary>
    /// Runs the analysis and returns the result without throwing — for callers that want to inspect
    /// warnings/info or handle failures themselves. Note that a misconfigured baseline path is a
    /// configuration error, not a finding, and still throws <see cref="FileNotFoundException"/>.
    /// </summary>
    /// <exception cref="FileNotFoundException">A baseline path was configured but no such file exists.</exception>
    /// <exception cref="InvalidOperationException">
    /// Zero migrations were found — usually the migrations live in a different assembly
    /// (<see cref="MigrationGuardOptions.MigrationsAssembly"/>); reporting that as clean would be a
    /// silent false green. Opt out with <see cref="MigrationGuardOptions.AllowNoMigrations"/>.
    /// Also when <see cref="MigrationGuardOptions.ReleaseRef"/> cannot be read, e.g. in a shallow clone.
    /// </exception>
    public static AnalysisResult Analyze<TContext>(Action<MigrationGuardOptions>? configure = null)
        where TContext : DbContext
    {
        (AnalysisResult result, MigrationGuardOptions options) = Run<TContext>(configure, AppContext.BaseDirectory);
        options.Report?.Invoke(DiagnosticFormatter.FormatReport(result));
        return result;
    }

    private static (AnalysisResult Result, MigrationGuardOptions Options) Run<TContext>(
        Action<MigrationGuardOptions>? configure, string directory) where TContext : DbContext
    {
        var options = new MigrationGuardOptions();
        configure?.Invoke(options);
        Assembly migrationsAssembly = options.MigrationsAssembly ?? typeof(TContext).Assembly;

        // CI passes an undefined variable as an empty string, which must not turn into "no release".
        if (options.ReleaseRef is not null && string.IsNullOrWhiteSpace(options.ReleaseRef))
            throw new ArgumentException("o.ReleaseRef requires a non-empty git ref. Leave it null to compare with no release.");

        // Before Build/Load, so that ActiveProvider in a migration is the one of the deployment. An explicit
        // DbProvider.Unknown() is non-null and correctly suppresses detection.
        string? detectionNote = null;
        if (ProviderDetector.Resolve(options.Provider, migrationsAssembly) is { } detection)
        {
            options.Provider = detection.Provider;
            detectionNote = detection.Note;
        }

        MigrationGuardConfiguration config = options.Build();

        IReadOnlySet<string> baseline = LoadBaseline(config.BaselinePath, typeof(TContext));

        IReadOnlyList<Type> migrationTypes =
            MigrationLoader.DiscoverMigrationTypes(migrationsAssembly, typeof(TContext));

        if (migrationTypes.Count == 0 && !options.AllowNoMigrations)
            throw new InvalidOperationException(
                $"No migrations found for {typeof(TContext).Name} in assembly " +
                $"'{migrationsAssembly.GetName().Name}'. If the migrations live in a different assembly " +
                "(MigrationsAssembly(...) in your provider configuration), set " +
                "o.MigrationsAssembly = typeof(SomeMigration).Assembly. If the project genuinely has no " +
                "migrations yet, set o.AllowNoMigrations = true.");

        ReleasedMigrations? released = null;
        if (options.ReleaseRef is { } releaseRef)
        {
            var repository = new GitRepository(directory, Environment.GetEnvironmentVariable("PATH"), "o.ReleaseRef");
            released = ReleasedMigrations.Read(
                repository.Resolve(releaseRef), typeof(TContext).Name, [.. migrationTypes.Select(MigrationLoader.MigrationIdOf)]);
        }

        LoadedMigrations loaded = LoadedMigrations.Read(migrationTypes, config.Provider.ActiveProvider, baseline, released?.Ids);
        if (loaded.Failures.Count > 0)
            ExceptionDispatchInfo.Throw(loaded.Failures[0].Error);

        // The process of the test runs on the EF Core that scaffolded the models, so it can read them itself.
        ReleaseContext? release = released is null
            ? null
            : ReleaseContext.Create(
                options.ReleaseRef!, released, config.Provider, migrationTypes, loaded, baseline, MigrationModelReader.Read);

        ColumnsLeftBehind? leftBehind = ColumnsLeftBehind.Find(
            config, typeof(TContext), migrationsAssembly, migrationTypes, loaded, baseline, released?.Ids, MigrationModelReader.Read);

        AnalysisResult result = new MigrationAnalyzer([.. MigrationAnalyzer.DefaultRules(), .. config.Rules])
            .Analyze(
                loaded.Migrations,
                config.CreateContext().With(release, leftBehind),
                config.CreateOptions(baseline, detectionNote is null ? null : [detectionNote]));
        return (result, options);
    }

    /// <summary>
    /// Writes a baseline file listing every current migration id of <typeparamref name="TContext"/> —
    /// one-off helper for adopting MigrationGuard in a project with existing migrations. Returns the
    /// number of ids written. Reads only the [Migration] attribute, so it works even for migrations
    /// whose dependencies cannot be loaded.
    /// </summary>
    public static int WriteBaseline<TContext>(string path, Action<MigrationGuardOptions>? configure = null)
        where TContext : DbContext
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        var options = new MigrationGuardOptions();
        configure?.Invoke(options);
        if (options.ReleaseRef is not null)
            throw new ArgumentException("o.ReleaseRef cannot be combined with WriteBaseline, which writes every migration id.");
        Assembly migrationsAssembly = options.MigrationsAssembly ?? typeof(TContext).Assembly;

        IReadOnlyList<string> ids = MigrationLoader.DiscoverMigrationIds(migrationsAssembly, typeof(TContext));

        // Same silent-green guard as the analysis path: writing an empty baseline for a mistyped context
        // or wrong assembly would look like success while covering nothing.
        if (ids.Count == 0 && !options.AllowNoMigrations)
            throw new InvalidOperationException(
                $"No migrations found for {typeof(TContext).Name} in assembly " +
                $"'{migrationsAssembly.GetName().Name}' — refusing to write an empty baseline. Set " +
                "o.MigrationsAssembly if they live elsewhere, or o.AllowNoMigrations = true if the " +
                "project genuinely has none yet.");

        File.WriteAllText(path, BaselineWriter.Render(ids));
        return ids.Count;
    }

    private static IReadOnlySet<string> LoadBaseline(string? path, Type contextType)
    {
        if (string.IsNullOrWhiteSpace(path))
            return new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (File.Exists(path))
            return BaselineLoader.Load(path);

        // Fall back to the context assembly's output directory (where test content files land).
        string? assemblyDir = Path.GetDirectoryName(contextType.Assembly.Location);
        if (assemblyDir is not null)
        {
            string candidate = Path.Combine(assemblyDir, path);
            if (File.Exists(candidate))
                return BaselineLoader.Load(candidate);
        }

        throw new FileNotFoundException($"Baseline file not found: {path}");
    }
}
