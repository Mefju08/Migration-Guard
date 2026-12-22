using Microsoft.EntityFrameworkCore.Migrations.Operations;
using MigrationGuard.Core.Tests.Support;

namespace MigrationGuard.Core.Tests;

public class AddIdentityColumnRuleTests
{
    private readonly AddIdentityColumnRule _rule = new();

    [Theory]
    [InlineData("IdentityByDefaultColumn")]
    [InlineData("IdentityAlwaysColumn")]
    [InlineData("SerialColumn")]
    public void Analyze_IdentityColumn_OnPostgreSql_ReportsError(string strategy)
    {
        MigrationInfo migration = Build.Migration(
            "001_Identity",
            [Build.IdentityColumn("Orders", "Sequence", strategy)]);

        Diagnostic diagnostic = Assert.Single(_rule.Analyze(migration, Build.PostgreSql()));

        Assert.Equal(RuleIds.MC0014, diagnostic.RuleId);
        Assert.Equal(Severity.Error, diagnostic.Severity);
        Assert.Contains("Sequence", diagnostic.Message);
    }

    [Fact]
    public void Analyze_IdentityColumn_AdviceSaysWhatAnIdentityNeeds()
    {
        MigrationInfo migration = Build.Migration("006_Identity", [Build.IdentityColumn("Orders", "Sequence")]);

        string? advice = Assert.Single(_rule.Analyze(migration, Build.PostgreSql())).SafeAlternative;

        Assert.Contains("SET DEFAULT nextval", advice);
        Assert.Contains("MC0004", advice); // measured: error 55000 while the column still allows NULL
    }

    [Fact]
    public void Analyze_MySqlIdentityColumn_ReportsError()
    {
        // Pomelo marks an AUTO_INCREMENT column with MySql:ValueGenerationStrategy = IdentityColumn;
        // "Concurrent DML is not permitted when adding an auto-increment column" (MySQL 8.4).
        MigrationInfo migration = Build.Migration(
            "005_Identity",
            [Build.MySqlIdentityColumn("Orders", "Sequence")]);

        Diagnostic diagnostic = Assert.Single(_rule.Analyze(migration, Build.MySql()));

        Assert.Equal(RuleIds.MC0014, diagnostic.RuleId);
        Assert.Equal(Severity.Error, diagnostic.Severity);
        Assert.Contains("Sequence", diagnostic.Message);
    }

    [Fact]
    public void Analyze_IdentityColumnOfOraclesProvider_ReportsError()
    {
        MigrationInfo migration = Build.Migration("005_Identity", [Build.OracleMySqlIdentityColumn("Orders", "Sequence")]);

        Assert.Equal(Severity.Error, Assert.Single(_rule.Analyze(migration, Build.MySql())).Severity);
    }

    [Fact]
    public void Analyze_IdentityColumnWithADefault_IsSilentOnlyForOraclesProvider()
    {
        // Measured: Oracle's provider then leaves AUTO_INCREMENT out, so a plain column is added.
        AddColumnOperation oracle = Build.OracleMySqlIdentityColumn("Orders", "Sequence");
        oracle.DefaultValue = 0;
        AddColumnOperation pomelo = Build.MySqlIdentityColumn("Orders", "Sequence");
        pomelo.DefaultValue = 0;

        Assert.Empty(_rule.Analyze(Build.Migration("005_Identity", [oracle]), Build.MySql()));
        Assert.Single(_rule.Analyze(Build.Migration("005_Identity", [pomelo]), Build.MySql()));
    }

    [Fact]
    public void Analyze_PostgresIdentityAnnotation_OnMySql_IsSilent()
    {
        // The MySQL profile reads only the annotations of the MySQL providers — an Npgsql one is ignored.
        MigrationInfo migration = Build.Migration(
            "006_Identity",
            [Build.IdentityColumn("Orders", "Sequence")]);

        Assert.Empty(_rule.Analyze(migration, Build.MySql()));
    }

    [Fact]
    public void Analyze_PlainColumn_IsSilent()
    {
        MigrationInfo migration = Build.Migration("002_Add", [Build.AddColumn("Orders", "Note")]);

        Assert.Empty(_rule.Analyze(migration, Build.PostgreSql()));
    }

    [Fact]
    public void Analyze_ColumnWithUnrelatedStrategy_IsSilent()
    {
        MigrationInfo migration = Build.Migration(
            "003_Add",
            [Build.IdentityColumn("Orders", "Sequence", strategy: "None")]);

        Assert.Empty(_rule.Analyze(migration, Build.PostgreSql()));
    }

    [Fact]
    public void Analyze_OnUnknownProvider_IsSilent()
    {
        MigrationInfo migration = Build.Migration("004_Identity", [Build.IdentityColumn("Orders", "Sequence")]);

        Assert.Empty(_rule.Analyze(migration, Build.UnknownProvider()));
    }
}
