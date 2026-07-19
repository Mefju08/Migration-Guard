using MigrationGuard.Core.Tests.Support;

namespace MigrationGuard.Core.Tests;

public class SetNotNullRuleTests
{
    private readonly SetNotNullRule _rule = new();

    [Fact]
    public void Analyze_MakeColumnNotNull_OnPostgreSql_ReportsError()
    {
        MigrationInfo migration = Build.Migration("001_NotNull", [Build.SetNotNull("Users", "Email")]);

        Diagnostic diagnostic = Assert.Single(_rule.Analyze(migration, Build.PostgreSql()));

        Assert.Equal(RuleIds.MC0004, diagnostic.RuleId);
        Assert.Equal(Severity.Error, diagnostic.Severity);
        Assert.Contains("Email", diagnostic.Message);
        Assert.NotNull(diagnostic.SafeAlternative);
    }

    [Fact]
    public void Analyze_OnUnknownProvider_IsSilent()
    {
        MigrationInfo migration = Build.Migration("002_NotNull", [Build.SetNotNull("Users", "Email")]);

        Assert.Empty(_rule.Analyze(migration, Build.UnknownProvider()));
    }

    [Fact]
    public void Analyze_OnSqlServer_ReportsWarningWithSchMLockAndOnlineAdvice()
    {
        // Verified: "ALTER TABLE acquires a schema modify (Sch-M) lock"; ONLINE = ON exists from 2016.
        MigrationInfo migration = Build.Migration("003_NotNull", [Build.SetNotNull("Users", "Email")]);

        Diagnostic diagnostic = Assert.Single(_rule.Analyze(migration, Build.SqlServer(2022)));

        Assert.Equal(Severity.Warning, diagnostic.Severity);
        Assert.Contains("Sch-M", diagnostic.Message);
        Assert.Contains("ONLINE = ON", diagnostic.SafeAlternative);
    }

    [Fact]
    public void Analyze_OnSqlServer2012_DoesNotAdviseOnlineAlterColumn()
    {
        // ONLINE = ON for ALTER COLUMN requires SQL Server 2016+ — advising it on 2012 is unactionable.
        MigrationInfo migration = Build.Migration("005_NotNull", [Build.SetNotNull("Users", "Email")]);

        Diagnostic diagnostic = Assert.Single(_rule.Analyze(migration, Build.SqlServer(2012)));

        Assert.DoesNotContain("WITH (ONLINE = ON)", diagnostic.SafeAlternative);
        Assert.Contains("2016+", diagnostic.SafeAlternative);
    }

    [Fact]
    public void Analyze_OnMySql_ReportsWarningAndSaysWritesContinue()
    {
        // "Rebuilds the table in place ... expensive operation" but "Permits Concurrent DML: Yes".
        MigrationInfo migration = Build.Migration("006_NotNull", [Build.SetNotNull("Users", "Email")]);

        Diagnostic diagnostic = Assert.Single(_rule.Analyze(migration, Build.MySql()));

        Assert.Equal(Severity.Warning, diagnostic.Severity);
        Assert.Contains("rebuilds the table in place", diagnostic.Message);
        Assert.Contains("reads and writes continue", diagnostic.Message);
    }

    [Fact]
    public void Analyze_AddColumn_IsSilent()
    {
        MigrationInfo migration = Build.Migration("004_Add", [Build.AddColumn("Users", "Age")]);

        Assert.Empty(_rule.Analyze(migration, Build.PostgreSql()));
    }
}
