using MigrationGuard.Core;
using MigrationGuard.Fixtures;
using MigrationGuard.ReleaseFixtures;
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

    private static AnalysisResult AnalyzeWithLargeTables(int version = 16) =>
        MigrationCheck.Analyze<FixturesContext>(o =>
        {
            o.Provider = DbProvider.PostgreSql(version);
            o.LargeTables = ["Orders", "Customers"];
        });

    private static string[] RulesFor(AnalysisResult result, string migrationSuffix) =>
        result.Diagnostics
            .Where(d => d.MigrationId.EndsWith(migrationSuffix, StringComparison.Ordinal))
            .Select(d => d.RuleId)
            .OrderBy(id => id, StringComparer.Ordinal)
            .ToArray();

    /// <summary>
    /// Per-migration contract on PostgreSQL 16 with no large tables declared (so MC0008/MC0011 stay
    /// silent — they are covered separately below).
    /// </summary>
    [Theory]
    [InlineData("InitialCreate")]                                                   // FK index on a brand-new table — not flagged (MC0003 new-table exemption)
    [InlineData("AddCustomerPhone")]                                                // nullable AddColumn — clean
    [InlineData("CreateCustomerEmailIndex", RuleIds.MC0003)]
    [InlineData("DropCustomerBio", RuleIds.MC0001)]
    [InlineData("RenameOrderNotes", RuleIds.MC0002)]
    [InlineData("CreateOrderTotalIndexSafe")]                                       // MC0003 suppressed by [SafeToRun]
    [InlineData("MakeCustomerPhoneRequired", RuleIds.MC0004)]
    [InlineData("AddCustomerReferral", RuleIds.MC0003, RuleIds.MC0006)]             // FK + its index
    [InlineData("AddOrderQuantity")]                                                // constant default on PG16 — metadata-only, safe
    [InlineData("WidenOrderQuantity", RuleIds.MC0005)]                              // int -> bigint rewrite
    [InlineData("AddOrderCreatedAt")]                                               // MC0011 only when the table is declared large
    [InlineData("AddOrderSummaryWithBackfill", RuleIds.MC0007, RuleIds.MC0009, RuleIds.MC0010)]
    [InlineData("AddOrderQuantityCheck", RuleIds.MC0012)]
    [InlineData("AddOrderTotalWithTax", RuleIds.MC0013)]                            // stored generated -> rewrite
    [InlineData("AddOrderSequence", RuleIds.MC0014)]                                // identity column -> rewrite
    [InlineData("AddOrderCodeUnique", RuleIds.MC0015)]
    [InlineData("AddOrderPayloadJson", RuleIds.MC0016)]
    [InlineData("CreateWideOrderIndex", RuleIds.MC0003, RuleIds.MC0017, RuleIds.MC0018)] // EF also drops the superseded IX_Orders_CustomerId
    [InlineData("DropWideOrderIndex", RuleIds.MC0003, RuleIds.MC0018)] // EF re-creates the FK index the wide one covered
    [InlineData("CreateCustomerNameIndexConcurrently")]                             // Npgsql generates CREATE INDEX CONCURRENTLY
    [InlineData("DropOrderSummaryOneWay", RuleIds.MC0001)]                          // no Down: Up is still analyzed
    [InlineData("DropOrderPayloadBlankReason", RuleIds.MC0001)]                     // [SafeToRun] without a reason suppresses nothing
    public void Migration_ProducesExactlyTheExpectedRules(string migrationSuffix, params string[] expectedRules)
    {
        AnalysisResult result = MigrationCheck.Analyze<FixturesContext>(Postgres);

        Assert.Equal(
            expectedRules.OrderBy(id => id, StringComparer.Ordinal).ToArray(),
            RulesFor(result, migrationSuffix));
    }

    [Fact]
    public void Fixtures_ExerciseEveryRule()
    {
        // MC0019 needs a history of its own: a column that stays behind would change the findings of the later migrations.
        AnalysisResult[] results = [AnalyzeWithLargeTables(), MigrationCheck.Analyze<ExpandContext>(Postgres)];

        string[] fired = results.SelectMany(result => result.Diagnostics).Select(d => d.RuleId).Distinct().OrderBy(id => id, StringComparer.Ordinal).ToArray();
        string[] all = MigrationAnalyzer.DefaultRules().Select(r => r.Id).OrderBy(id => id, StringComparer.Ordinal).ToArray();

        Assert.Equal(all, fired);
    }

    [Fact]
    public void Assert_PostgresWithBaseline_ThrowsAndSkipsTheBaselinedMigration()
    {
        MigrationGuardException ex = Assert.Throws<MigrationGuardException>(() =>
            MigrationCheck.Assert<FixturesContext>(o =>
            {
                o.Provider = DbProvider.PostgreSql(16);
                o.Baseline = Baseline;
            }));

        Assert.DoesNotContain(ex.Diagnostics, d => d.MigrationId.EndsWith("InitialCreate", StringComparison.Ordinal));
        Assert.Contains(ex.Diagnostics, d => d.RuleId == RuleIds.MC0001 && d.MigrationId.EndsWith("DropCustomerBio", StringComparison.Ordinal));
        Assert.Contains(ex.Diagnostics, d => d.RuleId == RuleIds.MC0002 && d.MigrationId.EndsWith("RenameOrderNotes", StringComparison.Ordinal));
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

        // The baselined InitialCreate is not judged: one fewer migration analyzed, and it is
        // counted as baselined (it carries no findings itself — its index is on a brand-new table).
        Assert.Equal(1, withBaseline.BaselinedMigrationCount);
        Assert.Equal(withoutBaseline.AnalyzedMigrationCount - 1, withBaseline.AnalyzedMigrationCount);
        Assert.DoesNotContain(withBaseline.Diagnostics, d => d.MigrationId.EndsWith("InitialCreate", StringComparison.Ordinal));
    }

    [Fact]
    public void Assert_UnknownProvider_SilencesProviderSpecificRules()
    {
        AnalysisResult result = MigrationCheck.Analyze<FixturesContext>();

        // Provider-specific rules stay silent...
        Assert.DoesNotContain(result.Diagnostics, d => d.RuleId is
            RuleIds.MC0003 or RuleIds.MC0004 or RuleIds.MC0005 or RuleIds.MC0006
            or RuleIds.MC0012 or RuleIds.MC0013 or RuleIds.MC0014 or RuleIds.MC0015 or RuleIds.MC0016);
        // ...while provider-agnostic ones still fire.
        Assert.Contains(result.Diagnostics, d => d.RuleId == RuleIds.MC0001);
        Assert.Contains(result.Diagnostics, d => d.RuleId == RuleIds.MC0002);
        Assert.Contains(result.Diagnostics, d => d.RuleId == RuleIds.MC0007);
    }

    [Fact]
    public void Assert_ErrorRulesDowngradedToWarning_DoesNotThrow()
    {
        Exception? thrown = Record.Exception(() =>
            MigrationCheck.Assert<FixturesContext>(o =>
            {
                o.Provider = DbProvider.PostgreSql(16);
                o.Severity(RuleIds.MC0001, Severity.Warning)
                 .Severity(RuleIds.MC0002, Severity.Warning)
                 .Severity(RuleIds.MC0003, Severity.Warning)
                 .Severity(RuleIds.MC0004, Severity.Warning)
                 .Severity(RuleIds.MC0005, Severity.Warning)
                 .Severity(RuleIds.MC0006, Severity.Warning)
                 .Severity(RuleIds.MC0012, Severity.Warning)
                 .Severity(RuleIds.MC0013, Severity.Warning)
                 .Severity(RuleIds.MC0014, Severity.Warning)
                 .Severity(RuleIds.MC0015, Severity.Warning)
                 .Severity(RuleIds.MC0018, Severity.Warning);
            }));

        Assert.Null(thrown);
    }

    [Fact]
    public void Assert_DisabledRule_IsNotReportedWhileOthersStillFire()
    {
        AnalysisResult result = MigrationCheck.Analyze<FixturesContext>(o =>
        {
            o.Provider = DbProvider.PostgreSql(16);
            o.Disable(RuleIds.MC0003);
        });

        Assert.DoesNotContain(result.Diagnostics, d => d.RuleId == RuleIds.MC0003);
        Assert.Contains(result.Diagnostics, d => d.RuleId == RuleIds.MC0001);
    }

    [Fact]
    public void Assert_AllErrorRulesDisabled_DoesNotThrow()
    {
        Exception? thrown = Record.Exception(() =>
            MigrationCheck.Assert<FixturesContext>(o =>
            {
                o.Provider = DbProvider.PostgreSql(16);
                foreach (IMigrationRule rule in MigrationAnalyzer.DefaultRules())
                    o.Disable(rule.Id);
            }));

        Assert.Null(thrown);
    }

    [Fact]
    public void Report_ThrownMessage_IsTheFormattedReport()
    {
        MigrationGuardException ex = Assert.Throws<MigrationGuardException>(() =>
            MigrationCheck.Assert<FixturesContext>(Postgres));

        Assert.Contains("MC0001 error:", ex.Message);
        Assert.Contains("safe:", ex.Message);
        Assert.Contains("Summary:", ex.Message);
    }

    [Fact]
    public void Report_PointsAtTheStatementWithThePathTheIdeCanOpen()
    {
        MigrationGuardException ex = Assert.Throws<MigrationGuardException>(() =>
            MigrationCheck.Assert<FixturesContext>(Postgres));

        Diagnostic finding = ex.Diagnostics.Single(d => d.MigrationId == "20260716160205_CreateCustomerEmailIndex");
        Assert.Equal(13, finding.Location?.Line);
        Assert.EndsWith("20260716160205_CreateCustomerEmailIndex.cs", finding.Location?.FilePath, StringComparison.Ordinal);
        Assert.Contains($"      at: {finding.Location!.FilePath}:13\n", ex.Message);
    }

    [Fact]
    public void Report_NamesTheBlankSafeToRunAndCountsEveryAnalyzedOperation()
    {
        MigrationGuardException ex = Assert.Throws<MigrationGuardException>(() =>
            MigrationCheck.Assert<FixturesContext>(Postgres));

        Assert.Contains("note: [SafeToRun] for MC0001 on 20261221224140_DropOrderPayloadBlankReason has no reason", ex.Message);
        // The one raw SQL operation is the UPDATE in AddOrderSummaryWithBackfill.
        Assert.Contains("Coverage: rules ran on 32 of 33 operations; 1 raw SQL operation(s) were not analyzed.", ex.Message);
    }

    [Theory]
    [InlineData("Npgsql.EntityFrameworkCore.PostgreSQL", "8.0.11.0")]
    [InlineData("Contoso.EntityFrameworkCore.Unknown", null)]
    public void Loader_ReadsTheProviderVersionTheMigrationsWereCompiledAgainst(string activeProvider, string? expected)
    {
        IReadOnlyList<MigrationInfo> migrations = MigrationLoader.Load(
            typeof(FixturesContext).Assembly, typeof(FixturesContext), activeProvider);

        Assert.All(migrations, m => Assert.Equal(expected, m.ProviderPackageVersion?.ToString()));
    }

    [Fact]
    public void Loader_ReadsTheEfCoreVersionTheMigrationsWereCompiledAgainst()
    {
        IReadOnlyList<MigrationInfo> migrations = MigrationLoader.Load(
            typeof(FixturesContext).Assembly, typeof(FixturesContext), "Contoso.EntityFrameworkCore.Unknown");

        Assert.All(migrations, m => Assert.Equal(8, m.EfCoreVersion?.Major));
    }

    // Large-table rules (MC0008 / MC0011) -------------------------------------

    [Fact]
    public void LargeTable_VolatileDefault_ReportsMC0011()
    {
        AnalysisResult result = AnalyzeWithLargeTables();

        // AddOrderPublicId uses gen_random_uuid(), AddOrderCreatedAt uses now(), which is evaluated once.
        Diagnostic diagnostic = Assert.Single(result.Diagnostics, d => d.RuleId == RuleIds.MC0011);
        Assert.EndsWith("AddOrderPublicId", diagnostic.MigrationId);
    }

    [Fact]
    public void LargeTable_ConstantDefaultOnPostgres16_DoesNotReportMC0011()
    {
        AnalysisResult result = AnalyzeWithLargeTables(version: 16);

        // AddOrderQuantity uses a constant default -> metadata-only on PostgreSQL 11+.
        Assert.DoesNotContain(result.Diagnostics, d =>
            d.RuleId == RuleIds.MC0011 && d.MigrationId.EndsWith("AddOrderQuantity", StringComparison.Ordinal));
    }

    [Fact]
    public void LargeTable_ConstantDefaultOnPostgres10_ReportsMC0011()
    {
        AnalysisResult result = AnalyzeWithLargeTables(version: 10);

        // Before PostgreSQL 11 even a constant default rewrites the table.
        Assert.Contains(result.Diagnostics, d =>
            d.RuleId == RuleIds.MC0011 && d.MigrationId.EndsWith("AddOrderQuantity", StringComparison.Ordinal));
    }

    [Fact]
    public void NoLargeTablesDeclared_LargeTableRulesStaySilent()
    {
        AnalysisResult result = MigrationCheck.Analyze<FixturesContext>(Postgres);

        Assert.DoesNotContain(result.Diagnostics, d => d.RuleId is RuleIds.MC0008 or RuleIds.MC0011);
    }
}
