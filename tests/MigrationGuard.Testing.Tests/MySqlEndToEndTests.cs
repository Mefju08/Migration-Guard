using MigrationGuard.Core;
using MigrationGuard.Fixtures;
using MigrationGuard.Testing;

namespace MigrationGuard.Testing.Tests;

/// <summary>
/// End-to-end coverage for <see cref="MySqlProfile"/> against a third real context whose migrations
/// were generated with the Pomelo MySQL provider. These pin the deliberate differences from PostgreSQL
/// that the rule facts policy produced from the MySQL 8.4 InnoDB Online DDL reference: index create/drop
/// is silent, a type change fires MC0005, and adding a stored generated / auto-increment column fires
/// MC0013/MC0014 (see docs/rules).
/// </summary>
public class MySqlEndToEndTests
{
    private static AnalysisResult AnalyzeMySql(bool largeTables = false) =>
        MigrationCheck.Analyze<MySqlFixturesContext>(o =>
        {
            o.Provider = DbProvider.MySql(8);
            if (largeTables)
                o.LargeTables = ["Widgets"];
        });

    private static string[] RulesFor(AnalysisResult result, string migrationSuffix) =>
        result.Diagnostics
            .Where(d => d.MigrationId.EndsWith(migrationSuffix, StringComparison.Ordinal))
            .Select(d => d.RuleId)
            .OrderBy(id => id, StringComparer.Ordinal)
            .ToArray();

    [Theory]
    [InlineData("MyInitialCreate")]                                       // CreateTable only — clean
    [InlineData("MyCreateWidgetNameIndex")]                               // index create is online -> silent
    [InlineData("MyMakeWidgetCodeRequired", RuleIds.MC0004, RuleIds.MC0007)] // Pomelo emits an UPDATE + NOT NULL
    [InlineData("MyWidenWidgetAmount", RuleIds.MC0005)]                   // int -> long is COPY-only
    [InlineData("MyWidenWidgetLabelSafe")]                               // varchar(40)->(60): same byte class
    [InlineData("MyAddWidgetCategory", RuleIds.MC0006)]                   // FK is COPY; the index stays silent
    [InlineData("MyAddWidgetTotalWithTax", RuleIds.MC0013)]              // stored generated rebuilds
    [InlineData("MyAddWidgetSequence", RuleIds.MC0014)]                  // AUTO_INCREMENT rebuilds
    [InlineData("MyAddWidgetQuantityCheck")]                             // MC0012 unverified for MySQL -> silent
    [InlineData("MyAddWidgetVersion")]                                   // MC0011 silent on MySQL 8 (instant)
    [InlineData("MyDropWidgetLegacy", RuleIds.MC0001)]                   // provider-agnostic rule still fires
    public void MySqlMigration_ProducesExactlyTheExpectedRules(string migrationSuffix, params string[] expectedRules)
    {
        AnalysisResult result = AnalyzeMySql();

        Assert.Equal(
            expectedRules.OrderBy(id => id, StringComparer.Ordinal).ToArray(),
            RulesFor(result, migrationSuffix));
    }

    [Fact]
    public void MySql_IndexCreation_IsSilent_UnlikePostgres()
    {
        // The headline contrast: the same CreateIndex fires MC0003 on PostgreSQL but is online on MySQL.
        AnalysisResult mysql = AnalyzeMySql();
        AnalysisResult postgres = MigrationCheck.Analyze<FixturesContext>(o => o.Provider = DbProvider.PostgreSql(16));

        Assert.DoesNotContain(mysql.Diagnostics, d => d.RuleId == RuleIds.MC0003);
        Assert.Contains(postgres.Diagnostics, d => d.RuleId == RuleIds.MC0003);
    }

    [Fact]
    public void MySql_SetNotNull_IsWarning_AndSaysWritesContinue()
    {
        AnalysisResult result = AnalyzeMySql();

        Diagnostic diagnostic = Assert.Single(result.Diagnostics, d => d.RuleId == RuleIds.MC0004);

        Assert.Equal(Severity.Warning, diagnostic.Severity);
        Assert.Contains("reads and writes continue", diagnostic.Message);
    }

    [Fact]
    public void MySql_TypeChange_IsError()
    {
        AnalysisResult result = AnalyzeMySql();

        Diagnostic diagnostic = Assert.Single(result.Diagnostics, d => d.RuleId == RuleIds.MC0005);

        Assert.Equal(Severity.Error, diagnostic.Severity);
        Assert.Contains("ALGORITHM=COPY", diagnostic.SafeAlternative);
    }

    [Fact]
    public void MySql_ConstantDefaultOnLargeTable_DoesNotReportMC0011()
    {
        // Deliberate contrast with SQL Server: on MySQL 8 ADD COLUMN is instant/metadata-only, so a
        // constant NOT NULL default is safe even on a large table.
        AnalysisResult result = AnalyzeMySql(largeTables: true);

        Assert.DoesNotContain(result.Diagnostics, d => d.RuleId == RuleIds.MC0011);
    }

    [Fact]
    public void MySql_LargeTableWithoutLockTimeout_ReportsMC0008_WithLockWaitTimeout()
    {
        AnalysisResult result = AnalyzeMySql(largeTables: true);

        Diagnostic diagnostic = result.Diagnostics.First(d => d.RuleId == RuleIds.MC0008);

        Assert.Equal(Severity.Info, diagnostic.Severity);
        Assert.Contains("lock_wait_timeout", diagnostic.SafeAlternative);
    }

    [Fact]
    public void MySql_UnverifiedOrSafeRules_StaySilent()
    {
        AnalysisResult result = AnalyzeMySql(largeTables: true);

        // Silent on MySQL, each for a verified reason (online DDL) or an unverified fact: index
        // create/drop, CHECK constraint, unique constraint, jsonb guidance.
        Assert.DoesNotContain(result.Diagnostics, d => d.RuleId is
            RuleIds.MC0003 or RuleIds.MC0012 or RuleIds.MC0015 or RuleIds.MC0016 or RuleIds.MC0018);
    }

    [Fact]
    public void MySqlContext_IsIsolatedFromOtherContexts()
    {
        AnalysisResult mysql = AnalyzeMySql(largeTables: true);
        AnalysisResult postgres = MigrationCheck.Analyze<FixturesContext>(o => o.Provider = DbProvider.PostgreSql(16));

        Assert.All(mysql.Diagnostics, d => Assert.Contains("_My", d.MigrationId, StringComparison.Ordinal));
        Assert.DoesNotContain(postgres.Diagnostics, d => d.MigrationId.Contains("_My", StringComparison.Ordinal));
    }
}
