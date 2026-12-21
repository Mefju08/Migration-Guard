using System.Reflection;
using Microsoft.EntityFrameworkCore;
using MigrationGuard.Core;

namespace MigrationGuard.Testing;

/// <summary>
/// Test-assertion entry point (SPEC §4, ADR-003). Resolves the migrations from the context's
/// assembly, runs the engine, and throws a <see cref="MigrationGuardException"/> with the full report
/// when any rule fires at Error severity.
/// </summary>
public static class MigrationCheck
{
    /// <summary>
    /// Assert with default options. The provider is auto-detected from the migrations assembly's
    /// references (Npgsql / SQL Server / Pomelo) unless you configure one via the overload; if it cannot
    /// be detected (ambiguous or absent), only provider-agnostic rules run.
    /// </summary>
    public static void Assert<TContext>() where TContext : DbContext =>
        Assert<TContext>(static _ => { });

    /// <summary>Assert with configured options, e.g. provider, large tables, baseline, severities.</summary>
    /// <exception cref="MigrationGuardException">A rule fired at Error severity; the message is the full report.</exception>
    /// <exception cref="FileNotFoundException">A baseline path was configured but no such file exists.</exception>
    public static void Assert<TContext>(Action<MigrationGuardOptions> configure) where TContext : DbContext
    {
        AnalysisResult result = Analyze<TContext>(configure);

        if (result.HasErrors)
            throw new MigrationGuardException(result.Diagnostics, DiagnosticFormatter.FormatReport(result));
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
    /// </exception>
    public static AnalysisResult Analyze<TContext>(Action<MigrationGuardOptions>? configure = null)
        where TContext : DbContext
    {
        var options = new MigrationGuardOptions();
        configure?.Invoke(options);
        Assembly migrationsAssembly = options.MigrationsAssembly ?? typeof(TContext).Assembly;

        // Auto-detect the provider only when the caller left it unset — before Build/Load, so the
        // detected ActiveProvider still drives which provider-specific annotations materialize
        // (MC0014). An explicit DbProvider.Unknown() is non-null and correctly suppresses detection.
        string? detectionNote = null;
        if (options.Provider is null && ProviderDetector.TryDetect(migrationsAssembly) is { } detection)
        {
            options.Provider = detection.Provider;
            detectionNote = detection.Note;
        }

        MigrationGuardConfiguration config = options.Build();

        // Load the baseline first so a baselined migration is never instantiated — one whose
        // dependencies cannot be resolved must not blow up a run that would skip it anyway. Its id comes
        // from the [Migration] attribute without instantiation; it flows through as an empty MigrationInfo
        // so it still counts toward BaselinedMigrationCount.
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

        IReadOnlyList<MigrationInfo> migrations = migrationTypes
            .Select(type => baseline.Contains(MigrationLoader.MigrationIdOf(type))
                ? new MigrationInfo(MigrationLoader.MigrationIdOf(type), [], [])
                : MigrationLoader.Read(type, config.Provider.ActiveProvider))
            .OrderBy(m => m.Id, StringComparer.Ordinal)
            .ToArray();

        return new MigrationAnalyzer([.. MigrationAnalyzer.DefaultRules(), .. config.Rules])
            .Analyze(
                migrations,
                config.CreateContext(),
                config.CreateOptions(baseline, detectionNote is null ? null : [detectionNote]));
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
