using Microsoft.EntityFrameworkCore;
using MigrationGuard.Core;
using MigrationGuard.Fixtures;
using MigrationGuard.FixturesHistory;

namespace MigrationGuard.Testing.Tests;

/// <summary>
/// Pins the adoption path and the silent-green guards: zero migrations must fail loudly (the classic
/// misconfiguration is migrations living in a different assembly), MigrationsAssembly must be
/// honored, and WriteBaseline must produce a file the loader reads back.
/// </summary>
public class AdoptionAndGuardTests
{
    /// <summary>A context whose migrations do not exist anywhere — lives in this test assembly.</summary>
    private class ContextWithoutMigrations : DbContext
    {
    }

    [Fact]
    public void Assert_ZeroMigrationsFound_ThrowsWithTheMigrationsAssemblyHint()
    {
        // Reporting "clean" here would be a silent false green: with migrations generated into a
        // separate assembly (MigrationsAssembly(...)), the default lookup finds nothing.
        var thrown = Assert.Throws<InvalidOperationException>(
            () => MigrationCheck.Assert<ContextWithoutMigrations>());

        Assert.Contains("No migrations found", thrown.Message);
        Assert.Contains("MigrationsAssembly", thrown.Message);
        Assert.Contains("AllowNoMigrations", thrown.Message);
    }

    [Fact]
    public void Analyze_ZeroMigrationsExplicitlyAllowed_ReturnsAnEmptyResult()
    {
        AnalysisResult result = MigrationCheck.Analyze<ContextWithoutMigrations>(o => o.AllowNoMigrations = true);

        Assert.Empty(result.Diagnostics);
        Assert.False(result.HasErrors);
    }

    [Fact]
    public void Analyze_MigrationsAssemblyOption_IsUsedForDiscovery()
    {
        // Plumbing check: pointing explicitly at the assembly that owns the migrations behaves like
        // the default lookup for a context living next to them.
        AnalysisResult viaOption = MigrationCheck.Analyze<FixturesContext>(o =>
        {
            o.Provider = DbProvider.PostgreSql(16);
            o.MigrationsAssembly = typeof(FixturesContext).Assembly;
        });

        Assert.NotEmpty(viaOption.Diagnostics);
        Assert.True(viaOption.AnalyzedMigrationCount > 0);
    }

    [Fact]
    public void Analyze_AmbiguousProviderReferences_StaysUnknown()
    {
        // The shared Fixtures assembly references three providers (Npgsql + SqlServer + Pomelo), so
        // auto-detection must fail closed rather than guess — leaving the unknown-provider behavior.
        AnalysisResult result = MigrationCheck.Analyze<FixturesContext>();

        Assert.Contains(result.Notes, n => n.Contains("provider not configured", StringComparison.Ordinal));
        Assert.DoesNotContain(result.Notes, n => n.Contains("auto-detected", StringComparison.Ordinal));
        Assert.DoesNotContain(result.Diagnostics, d => d.RuleId == RuleIds.MC0003); // provider-specific -> silent
        Assert.Contains(result.Diagnostics, d => d.RuleId == RuleIds.MC0001);       // provider-agnostic -> fires
    }

    [Theory]
    [InlineData("MergedBranchContext", 0)] // the column is NOT NULL already
    [InlineData("UnreadableHistoryContext", 1)] // a migration in between cannot be read, so nobody knows
    public void Analyze_EarlierMigrationsAreInTheBaseline_TheyStillCountAsHistory(string context, int findings)
    {
        AnalysisResult result = context == nameof(MergedBranchContext)
            ? AnalyzeWithout<MergedBranchContext>(DbProvider.PostgreSql(16), skipped: 3)
            : AnalyzeWithout<UnreadableHistoryContext>(DbProvider.PostgreSql(16), skipped: 3);

        Assert.Equal(findings, result.Diagnostics.Count(d => d.RuleId == RuleIds.MC0004));
        Assert.Equal((1, 3), (result.AnalyzedMigrationCount, result.BaselinedMigrationCount));
    }

    /// <summary>No rule is an exception: here every migration counts as a deployment of its own.</summary>
    [Fact]
    public void Analyze_EarlierMigrationsAreInTheBaseline_FindsTheSameInTheOthers()
    {
        AssertSameFindings<FixturesContext>(DbProvider.PostgreSql(16));
        AssertSameFindings<SqlServerFixturesContext>(DbProvider.SqlServer(2022));
        AssertSameFindings<MySqlFixturesContext>(DbProvider.MySql(8));
        AssertSameFindings<UntypedFixturesContext>(DbProvider.SqlServer(2022));
        AssertSameFindings<MergedBranchContext>(DbProvider.PostgreSql(16));

        static void AssertSameFindings<TContext>(ProviderProfile provider) where TContext : DbContext
        {
            IReadOnlyList<string> ids = MigrationLoader.DiscoverMigrationIds(typeof(TContext).Assembly, typeof(TContext));
            IReadOnlyList<Diagnostic> full = AnalyzeWithout<TContext>(provider, skipped: 0).Diagnostics;
            for (int skipped = 1; skipped < ids.Count; skipped++)
                Assert.Equal(
                    full.Where(d => ids.Skip(skipped).Contains(d.MigrationId)),
                    AnalyzeWithout<TContext>(provider, skipped).Diagnostics);
        }
    }

    private static AnalysisResult AnalyzeWithout<TContext>(ProviderProfile provider, int skipped) where TContext : DbContext
    {
        string path = Path.Combine(Path.GetTempPath(), $"mg-baseline-{Guid.NewGuid():N}.json");
        File.WriteAllText(path, BaselineWriter.Render(
            [.. MigrationLoader.DiscoverMigrationIds(typeof(TContext).Assembly, typeof(TContext)).Take(skipped)]));
        try
        {
            return MigrationCheck.Analyze<TContext>(o =>
            {
                o.Provider = provider;
                o.Baseline = path;
            });
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void WriteBaseline_RoundTrips_AndMakesTheCurrentHistoryPassClean()
    {
        string path = Path.Combine(Path.GetTempPath(), $"mg-baseline-{Guid.NewGuid():N}.json");

        int written = MigrationCheck.WriteBaseline<FixturesContext>(path);

        Assert.True(written > 0);
        Assert.Equal(written, BaselineLoader.Load(path).Count);

        // The whole existing history is baselined, so the strictest analysis comes back clean —
        // exactly the brownfield adoption moment.
        AnalysisResult result = MigrationCheck.Analyze<FixturesContext>(o =>
        {
            o.Provider = DbProvider.PostgreSql(16);
            o.Baseline = path;
        });

        Assert.Empty(result.Diagnostics);
        Assert.Equal(written, result.BaselinedMigrationCount);
        Assert.Equal(0, result.AnalyzedMigrationCount);
    }
}
