extern alias Oracle;
extern alias Pomelo;

using Microsoft.EntityFrameworkCore;
using MigrationGuard.Core;
using MigrationGuard.Testing;

namespace MigrationGuard.Testing.Tests;

/// <summary>
/// Migrations of two EF Core providers for MySQL; Microting's is in MigrationGuard.Testing.Ef11.Tests. In each
/// assembly one migration drops a table only when <c>ActiveProvider</c> is the name of its own provider.
/// </summary>
public class MySqlProviderTests
{
    [Fact]
    public void Analyze_PomeloMigrations_ReportsWhatRebuildsTheTable() =>
        AssertRules<Pomelo::MigrationGuard.FixturesMySql.GadgetContext>(RuleIds.MC0001, RuleIds.MC0013, RuleIds.MC0014);

    /// <summary>Oracle's provider leaves STORED and, next to a default, AUTO_INCREMENT out of the SQL (measured).</summary>
    [Fact]
    public void Analyze_OracleMigrations_ReportsOnlyTheDroppedTable() =>
        AssertRules<Oracle::MigrationGuard.FixturesMySql.GadgetContext>(RuleIds.MC0001);

    private static void AssertRules<TContext>(params string[] rules) where TContext : DbContext, new()
    {
        using var context = new TContext();
        Assert.Equal(
            context.Database.ProviderName,
            ProviderDetector.TryDetect(typeof(TContext).Assembly)?.Provider.ActiveProvider);

        AnalysisResult detected = MigrationCheck.Analyze<TContext>();
        AnalysisResult configured = MigrationCheck.Analyze<TContext>(o => o.Provider = DbProvider.MySql(9));

        Assert.Equal(rules, detected.Diagnostics.Select(d => d.RuleId).Order(StringComparer.Ordinal));
        Assert.Equal(rules, configured.Diagnostics.Select(d => d.RuleId).Order(StringComparer.Ordinal));
        Assert.Contains("auto-detected as MySQL", Assert.Single(detected.Notes));
        Assert.Empty(configured.Notes);
    }
}
