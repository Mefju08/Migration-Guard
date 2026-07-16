using MigrationGuard.Core.Tests.Support;

namespace MigrationGuard.Core.Tests;

public class AlterColumnTypeRuleTests
{
    private readonly AlterColumnTypeRule _rule = new();

    [Fact]
    public void Analyze_IntToBigint_OnPostgreSql_ReportsError()
    {
        MigrationInfo migration = Build.Migration(
            "001_Widen",
            [Build.AlterColumnType("Orders", "Id", typeof(int), typeof(long), "integer", "bigint")]);

        Diagnostic diagnostic = Assert.Single(_rule.Analyze(migration, Build.PostgreSql()));

        Assert.Equal(RuleIds.MC0005, diagnostic.RuleId);
        Assert.Equal(Severity.Error, diagnostic.Severity);
        Assert.Contains("Id", diagnostic.Message);
    }

    [Fact]
    public void Analyze_VarcharWidened_OnPostgreSql_IsSilent()
    {
        // Verified no-rewrite case: widening a varchar length limit.
        MigrationInfo migration = Build.Migration(
            "002_Widen",
            [Build.AlterColumnType("Users", "Name", typeof(string), typeof(string), "character varying(50)", "character varying(200)")]);

        Assert.Empty(_rule.Analyze(migration, Build.PostgreSql()));
    }

    [Fact]
    public void Analyze_VarcharToText_OnPostgreSql_IsSilent()
    {
        MigrationInfo migration = Build.Migration(
            "003_ToText",
            [Build.AlterColumnType("Users", "Bio", typeof(string), typeof(string), "character varying(200)", "text")]);

        Assert.Empty(_rule.Analyze(migration, Build.PostgreSql()));
    }

    [Fact]
    public void Analyze_OnUnknownProvider_IsSilent()
    {
        MigrationInfo migration = Build.Migration(
            "004_Widen",
            [Build.AlterColumnType("Orders", "Id", typeof(int), typeof(long), "integer", "bigint")]);

        Assert.Empty(_rule.Analyze(migration, Build.UnknownProvider()));
    }

    [Fact]
    public void Analyze_SetNotNullWithoutTypeChange_IsSilent()
    {
        MigrationInfo migration = Build.Migration("005_NotNull", [Build.SetNotNull("Users", "Email")]);

        Assert.Empty(_rule.Analyze(migration, Build.PostgreSql()));
    }
}
