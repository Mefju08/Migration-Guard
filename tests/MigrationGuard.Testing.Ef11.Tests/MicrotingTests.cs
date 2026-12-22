using MigrationGuard.Core;
using MigrationGuard.FixturesMySql;

namespace MigrationGuard.Testing.Ef11.Tests;

/// <summary>Microting's provider continues Pomelo for EF Core 10 and 11, from 10.0.6 under its own name.</summary>
public class MicrotingTests
{
    [Fact]
    public void Analyze_MicrotingMigrations_DetectsMySqlUnderTheNameTheMigrationAsksFor()
    {
        using var context = new GadgetContext();
        Assert.Equal(
            context.Database.ProviderName,
            ProviderDetector.TryDetect(typeof(GadgetContext).Assembly)?.Provider.ActiveProvider);

        AnalysisResult result = MigrationCheck.Analyze<GadgetContext>();

        // MC0001: the migration drops a table only when ActiveProvider is Microting's.
        Assert.Equal(
            [RuleIds.MC0001, RuleIds.MC0013, RuleIds.MC0014],
            result.Diagnostics.Select(d => d.RuleId).Order(StringComparer.Ordinal));
    }
}
