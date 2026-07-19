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
}
