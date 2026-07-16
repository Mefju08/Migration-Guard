using MigrationGuard.Core;
using MigrationGuard.Fixtures;
using MigrationGuard.Testing;

namespace MigrationGuard.Testing.Tests;

/// <summary>
/// End-to-end: run the engine against the real dotnet-ef-generated fixture migrations through the
/// public <see cref="MigrationCheck"/> API (SPEC §9 DoD #1).
/// </summary>
public class MigrationCheckEndToEndTests
{
    private const string Baseline = "migrationguard.baseline.json";

    private static void Postgres(MigrationGuardOptions o) => o.Provider = DbProvider.PostgreSql(16);

    [Fact]
    public void Assert_PostgresWithBaseline_ReportsExactlyTheExpectedDiagnostics()
    {
        MigrationGuardException ex = Assert.Throws<MigrationGuardException>(() =>
            MigrationCheck.Assert<FixturesContext>(o =>
            {
                o.Provider = DbProvider.PostgreSql(16);
                o.Baseline = Baseline;
            }));

        Assert.Equal(3, ex.Diagnostics.Count);
        Assert.Contains(ex.Diagnostics, d => d.RuleId == RuleIds.MC0001 && d.MigrationId.EndsWith("DropCustomerBio", StringComparison.Ordinal));
        Assert.Contains(ex.Diagnostics, d => d.RuleId == RuleIds.MC0002 && d.MigrationId.EndsWith("RenameOrderNotes", StringComparison.Ordinal));
        Assert.Contains(ex.Diagnostics, d => d.RuleId == RuleIds.MC0003 && d.MigrationId.EndsWith("CreateCustomerEmailIndex", StringComparison.Ordinal));
    }

    [Fact]
    public void Assert_SafeToRunMigration_IsSuppressed()
    {
        AnalysisResult result = MigrationCheck.Analyze<FixturesContext>(Postgres);

        Assert.DoesNotContain(result.Diagnostics, d => d.MigrationId.EndsWith("CreateOrderTotalIndexSafe", StringComparison.Ordinal));
    }

    [Fact]
    public void Assert_Baseline_SkipsTheInitialMigration()
    {
        AnalysisResult withoutBaseline = MigrationCheck.Analyze<FixturesContext>(Postgres);
        AnalysisResult withBaseline = MigrationCheck.Analyze<FixturesContext>(o =>
        {
            o.Provider = DbProvider.PostgreSql(16);
            o.Baseline = Baseline;
        });

        Assert.Contains(withoutBaseline.Diagnostics, d => d.MigrationId.EndsWith("InitialCreate", StringComparison.Ordinal));
        Assert.DoesNotContain(withBaseline.Diagnostics, d => d.MigrationId.EndsWith("InitialCreate", StringComparison.Ordinal));
        Assert.Equal(withoutBaseline.Diagnostics.Count - 1, withBaseline.Diagnostics.Count);
    }

    [Fact]
    public void Assert_UnknownProvider_SilencesTheIndexRule()
    {
        AnalysisResult result = MigrationCheck.Analyze<FixturesContext>();

        Assert.DoesNotContain(result.Diagnostics, d => d.RuleId == RuleIds.MC0003);
        Assert.Contains(result.Diagnostics, d => d.RuleId == RuleIds.MC0001);
        Assert.Contains(result.Diagnostics, d => d.RuleId == RuleIds.MC0002);
    }

    [Fact]
    public void Assert_SeverityDowngradedToWarning_DoesNotThrow()
    {
        Exception? thrown = Record.Exception(() =>
            MigrationCheck.Assert<FixturesContext>(o =>
            {
                o.Provider = DbProvider.PostgreSql(16);
                o.Severity(RuleIds.MC0001, Severity.Warning)
                 .Severity(RuleIds.MC0002, Severity.Warning)
                 .Severity(RuleIds.MC0003, Severity.Warning);
            }));

        Assert.Null(thrown);
    }

    [Fact]
    public void Report_ThrownMessage_IsTheFormattedReport()
    {
        MigrationGuardException ex = Assert.Throws<MigrationGuardException>(() =>
            MigrationCheck.Assert<FixturesContext>(o =>
            {
                o.Provider = DbProvider.PostgreSql(16);
                o.Baseline = Baseline;
            }));

        Assert.Contains("MC0001 error:", ex.Message);
        Assert.Contains("safe:", ex.Message);
        Assert.Contains("Summary:", ex.Message);
    }
}
