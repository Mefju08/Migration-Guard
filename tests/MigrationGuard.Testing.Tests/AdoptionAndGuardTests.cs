using Microsoft.EntityFrameworkCore;
using MigrationGuard.Core;
using MigrationGuard.Fixtures;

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
