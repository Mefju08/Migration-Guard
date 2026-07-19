using MigrationGuard.Core;
using MigrationGuard.SplitFixtures.Domain;
using MigrationGuard.SplitFixtures.Migrations;
using MigrationGuard.Testing;

namespace MigrationGuard.Testing.Tests;

/// <summary>
/// The split layout in the Testing package: the context lives in the Domain assembly, its migrations in
/// another. Pointing <see cref="MigrationGuardOptions.MigrationsAssembly"/> at the migrations assembly
/// is what makes the analysis find them — and NOT setting it correctly triggers the zero-migrations
/// guard rather than a false "clean".
/// </summary>
public class SplitLayoutTests
{
    [Fact]
    public void Analyze_WithMigrationsAssembly_FindsSplitMigrations()
    {
        AnalysisResult result = MigrationCheck.Analyze<SplitContext>(o =>
        {
            o.Provider = DbProvider.PostgreSql(16);
            o.MigrationsAssembly = typeof(SplitContextFactory).Assembly;
        });

        Diagnostic diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal(RuleIds.MC0003, diagnostic.RuleId);
        Assert.Equal(Severity.Error, diagnostic.Severity);
    }

    [Fact]
    public void Analyze_WithoutMigrationsAssembly_ThrowsBecauseContextAssemblyHasNoMigrations()
    {
        // The context's own assembly (Domain) contains no migrations — the default lookup finds nothing,
        // and a green run that analyzed nothing would be the silent-green trap.
        Assert.ThrowsAny<Exception>(() =>
            MigrationCheck.Analyze<SplitContext>(o => o.Provider = DbProvider.PostgreSql(16)));
    }

    [Fact]
    public void Analyze_SplitLayoutWithoutProvider_AutoDetectsPostgresAndNotes()
    {
        // No provider set: the migrations assembly references only Npgsql, so it is auto-detected.
        AnalysisResult result = MigrationCheck.Analyze<SplitContext>(o =>
            o.MigrationsAssembly = typeof(SplitContextFactory).Assembly);

        Assert.Contains(result.Diagnostics, d => d.RuleId == RuleIds.MC0003);
        Assert.Contains(result.Notes, n => n.Contains("auto-detected as PostgreSQL", StringComparison.Ordinal));
        Assert.DoesNotContain(result.Notes, n => n.Contains("provider not configured", StringComparison.Ordinal));
    }

    [Fact]
    public void Analyze_ExplicitUnknownProvider_SuppressesDetection()
    {
        // An explicit Unknown() must NOT trigger detection — the caller said "no provider" on purpose.
        AnalysisResult result = MigrationCheck.Analyze<SplitContext>(o =>
        {
            o.Provider = DbProvider.Unknown();
            o.MigrationsAssembly = typeof(SplitContextFactory).Assembly;
        });

        Assert.DoesNotContain(result.Diagnostics, d => d.RuleId == RuleIds.MC0003);
        Assert.Contains(result.Notes, n => n.Contains("provider not configured", StringComparison.Ordinal));
    }
}
