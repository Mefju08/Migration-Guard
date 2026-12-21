using MigrationGuard.Core;
using MigrationGuard.Fixtures;
using MigrationGuard.Testing;

namespace MigrationGuard.Testing.Tests;

/// <summary>
/// End-to-end coverage for <see cref="SqlServerProfile"/> against a second real context whose
/// migrations were generated with the SQL Server provider. These tests pin the deliberate differences
/// from PostgreSQL that the rule facts policy produced (see docs/rules/MC0003.md, MC0005.md, MC0011.md).
/// </summary>
public class SqlServerEndToEndTests
{
    private static AnalysisResult AnalyzeSqlServer(bool largeTables = false) =>
        MigrationCheck.Analyze<SqlServerFixturesContext>(o =>
        {
            o.Provider = DbProvider.SqlServer(2022);
            if (largeTables)
                o.LargeTables = ["Products"];
        });

    private static string[] RulesFor(AnalysisResult result, string migrationSuffix) =>
        result.Diagnostics
            .Where(d => d.MigrationId.EndsWith(migrationSuffix, StringComparison.Ordinal))
            .Select(d => d.RuleId)
            .OrderBy(id => id, StringComparer.Ordinal)
            .ToArray();

    [Theory]
    [InlineData("SqlInitialCreate")]                                          // CreateTable only — clean
    [InlineData("SqlCreateProductNameIndex", RuleIds.MC0003)]
    [InlineData("SqlMakeProductCodeRequired", RuleIds.MC0004)]                // Sch-M lock — verified
    [InlineData("SqlWidenProductAmount")]                                     // MC0005 unverified -> silent
    [InlineData("SqlAddProductCategory", RuleIds.MC0003, RuleIds.MC0006)]     // FK validated WITH CHECK under Sch-M
    [InlineData("SqlDropProductLegacy", RuleIds.MC0001)]                      // provider-agnostic rule still fires
    [InlineData("SqlAddProductVersion")]                                      // MC0011 only when the table is declared large
    [InlineData("SqlCreateProductCodeIndexOnline")]                           // the provider builds it WITH (ONLINE = ON)
    public void SqlServerMigration_ProducesExactlyTheExpectedRules(string migrationSuffix, params string[] expectedRules)
    {
        AnalysisResult result = AnalyzeSqlServer();

        Assert.Equal(
            expectedRules.OrderBy(id => id, StringComparer.Ordinal).ToArray(),
            RulesFor(result, migrationSuffix));
    }

    [Fact]
    public void SqlServer_IndexCreation_IsWarningNotError()
    {
        AnalysisResult result = AnalyzeSqlServer();

        Diagnostic[] indexDiagnostics = result.Diagnostics.Where(d => d.RuleId == RuleIds.MC0003).ToArray();

        Assert.NotEmpty(indexDiagnostics);
        Assert.All(indexDiagnostics, d => Assert.Equal(Severity.Warning, d.Severity));
        Assert.Contains("ONLINE = ON", indexDiagnostics[0].SafeAlternative);
    }

    [Fact]
    public void PostgreSql_IndexCreation_IsError()
    {
        // The documented contrast: PostgreSQL's plain CREATE INDEX blocks writes -> Error.
        AnalysisResult result = MigrationCheck.Analyze<FixturesContext>(o => o.Provider = DbProvider.PostgreSql(16));

        Diagnostic[] indexDiagnostics = result.Diagnostics.Where(d => d.RuleId == RuleIds.MC0003).ToArray();

        Assert.NotEmpty(indexDiagnostics);
        Assert.All(indexDiagnostics, d => Assert.Equal(Severity.Error, d.Severity));
    }

    [Fact]
    public void SqlServer_UnverifiedRules_StaySilent()
    {
        AnalysisResult result = AnalyzeSqlServer(largeTables: true);

        // These model facts not verified for SQL Server (type-change rewrite list, generated/identity
        // column rewrites, unique-constraint locking, jsonb guidance) — the profile stays silent rather
        // than inventing advice. MC0004/MC0006/MC0012 are no longer here: the Sch-M lock and WITH CHECK
        // validation are documented, so they now fire (see the Theory above).
        Assert.DoesNotContain(result.Diagnostics, d => d.RuleId is
            RuleIds.MC0005 or RuleIds.MC0013 or RuleIds.MC0014 or RuleIds.MC0015 or RuleIds.MC0016);
    }

    [Fact]
    public void SqlServer_SetNotNull_IsWarningNotError()
    {
        AnalysisResult result = AnalyzeSqlServer();

        Diagnostic diagnostic = Assert.Single(result.Diagnostics, d => d.RuleId == RuleIds.MC0004);

        // Warning, not Error: the Sch-M lock is documented but the validation scan is not spelled out,
        // and ONLINE = ON (2016+) exists as a mitigation. PostgreSQL keeps Error for the same operation.
        Assert.Equal(Severity.Warning, diagnostic.Severity);
    }

    [Fact]
    public void SqlServer_ConstantDefaultOnLargeTable_ReportsMC0011()
    {
        AnalysisResult result = AnalyzeSqlServer(largeTables: true);

        // SqlAddProductVersion uses a CONSTANT default. On PostgreSQL 11+ that is metadata-only and stays
        // silent (see MigrationCheckEndToEndTests.LargeTable_ConstantDefaultOnPostgres16_DoesNotReportMC0011);
        // on SQL Server the behavior is edition-dependent and unverified, so we flag it conservatively.
        Diagnostic diagnostic = Assert.Single(
            result.Diagnostics,
            d => d.RuleId == RuleIds.MC0011 && d.MigrationId.EndsWith("SqlAddProductVersion", StringComparison.Ordinal));

        Assert.Equal(Severity.Warning, diagnostic.Severity);
    }

    [Fact]
    public void SqlServer_LargeTableWithoutLockTimeout_ReportsMC0008()
    {
        AnalysisResult result = AnalyzeSqlServer(largeTables: true);

        Diagnostic diagnostic = result.Diagnostics.First(d => d.RuleId == RuleIds.MC0008);

        Assert.Equal(Severity.Info, diagnostic.Severity);
        Assert.Contains("LOCK_TIMEOUT", diagnostic.SafeAlternative);
    }

    [Fact]
    public void Contexts_AreIsolatedByDbContextAttribute()
    {
        AnalysisResult postgres = MigrationCheck.Analyze<FixturesContext>(o => o.Provider = DbProvider.PostgreSql(16));
        AnalysisResult sqlServer = AnalyzeSqlServer(largeTables: true);

        Assert.DoesNotContain(postgres.Diagnostics, d => d.MigrationId.Contains("_Sql", StringComparison.Ordinal));
        Assert.All(sqlServer.Diagnostics, d => Assert.Contains("_Sql", d.MigrationId, StringComparison.Ordinal));
    }
}
