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
    /// <summary>Assert with default options (unknown provider unless configured — see the overload).</summary>
    public static void Assert<TContext>() where TContext : DbContext =>
        Assert<TContext>(static _ => { });

    /// <summary>Assert with configured options, e.g. provider, large tables, baseline, severities.</summary>
    /// <exception cref="MigrationGuardException">A rule fired at Error severity; the message is the full report.</exception>
    /// <exception cref="FileNotFoundException">A baseline path was configured but no such file exists.</exception>
    public static void Assert<TContext>(Action<MigrationGuardOptions> configure) where TContext : DbContext
    {
        AnalysisResult result = Analyze<TContext>(configure);

        if (result.HasErrors)
            throw new MigrationGuardException(result.Diagnostics, DiagnosticFormatter.FormatReport(result.Diagnostics));
    }

    /// <summary>
    /// Runs the analysis and returns the result without throwing — for callers that want to inspect
    /// warnings/info or handle failures themselves. Note that a misconfigured baseline path is a
    /// configuration error, not a finding, and still throws <see cref="FileNotFoundException"/>.
    /// </summary>
    /// <exception cref="FileNotFoundException">A baseline path was configured but no such file exists.</exception>
    public static AnalysisResult Analyze<TContext>(Action<MigrationGuardOptions>? configure = null)
        where TContext : DbContext
    {
        var options = new MigrationGuardOptions();
        configure?.Invoke(options);
        MigrationGuardConfiguration config = options.Build();

        IReadOnlyList<MigrationInfo> migrations =
            MigrationLoader.Load(typeof(TContext).Assembly, typeof(TContext), config.Provider.ActiveProvider);

        IReadOnlySet<string> baseline = LoadBaseline(config.BaselinePath, typeof(TContext));

        return MigrationAnalyzer
            .CreateDefault()
            .Analyze(migrations, config.CreateContext(), config.CreateOptions(baseline));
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
