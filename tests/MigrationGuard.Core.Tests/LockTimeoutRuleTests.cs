using Microsoft.EntityFrameworkCore.Migrations.Operations;
using MigrationGuard.Core.Tests.Support;

namespace MigrationGuard.Core.Tests;

public class LockTimeoutRuleTests
{
    private readonly LockTimeoutRule _rule = new();

    [Fact]
    public void Analyze_LargeTableWithoutLockTimeout_OnPostgreSql_ReportsInfo()
    {
        MigrationInfo migration = Build.Migration("001_Large", [Build.AddColumn("users", "age")]);

        Diagnostic diagnostic = Assert.Single(_rule.Analyze(migration, Build.PostgreSql(16, "users")));

        Assert.Equal(RuleIds.MC0008, diagnostic.RuleId);
        Assert.Equal(Severity.Info, diagnostic.Severity);
    }

    [Fact]
    public void Analyze_LargeTableWithLockTimeoutSql_IsSilent()
    {
        MigrationInfo migration = Build.Migration(
            "002_Large",
            [Build.Sql("SET lock_timeout = '5s'"), Build.AddColumn("users", "age")]);

        Assert.Empty(_rule.Analyze(migration, Build.PostgreSql(16, "users")));
    }

    [Fact]
    public void Analyze_NonLargeTable_IsSilent()
    {
        MigrationInfo migration = Build.Migration("003_Small", [Build.AddColumn("audit", "note")]);

        Assert.Empty(_rule.Analyze(migration, Build.PostgreSql(16, "users")));
    }

    [Fact]
    public void Analyze_LargeTableWithoutLockTimeout_OnMySql_ReportsInfo()
    {
        MigrationInfo migration = Build.Migration("005_Large", [Build.AddColumn("users", "age")]);

        Diagnostic diagnostic = Assert.Single(_rule.Analyze(migration, Build.MySql(8, "users")));

        Assert.Equal(RuleIds.MC0008, diagnostic.RuleId);
        Assert.Contains("lock_wait_timeout", diagnostic.SafeAlternative);
    }

    [Fact]
    public void Analyze_LargeTableWithLockWaitTimeoutSql_OnMySql_IsSilent()
    {
        // MySQL's own advice uses lock_wait_timeout, which does not contain the substring "lock_timeout"
        // — a migration that follows the advice must not still be flagged.
        MigrationInfo migration = Build.Migration(
            "006_Large",
            [Build.Sql("SET SESSION lock_wait_timeout = 5"), Build.AddColumn("users", "age")]);

        Assert.Empty(_rule.Analyze(migration, Build.MySql(8, "users")));
    }

    [Fact]
    public void Analyze_LargeTableFromTheSameMigration_IsSilent()
    {
        // Nobody waits for a table that nobody uses yet.
        MigrationInfo migration = Build.Migration("007_New", [Build.CreateTable("users"), Build.CreateIndex("users", "ix_users_age", "age")]);

        Assert.Empty(_rule.Analyze(migration, Build.PostgreSql(16, "users")));
    }

    [Fact]
    public void Analyze_ForeignKeyToALargeTable_IsReported()
    {
        // Both ways lock the parent, and MC0006 does not report a new table.
        CreateTableOperation inline = Build.CreateTable("orders");
        inline.ForeignKeys.Add(Build.AddForeignKey("orders", "fk_orders_users", "users"));
        MigrationOperation[][] migrations =
            [[inline], [Build.CreateTable("orders"), Build.AddForeignKey("orders", "fk_orders_users", "users")]];

        Assert.All(migrations, up =>
        {
            MigrationInfo migration = Build.Migration("008_Parent", up);
            Assert.Single(_rule.Analyze(migration, Build.PostgreSql(16, "users")));
            Assert.Empty(_rule.Analyze(migration, Build.PostgreSql(16, "orders")));
        });
    }

    [Fact]
    public void Analyze_OnUnknownProvider_IsSilent()
    {
        MigrationInfo migration = Build.Migration("004_Large", [Build.AddColumn("users", "age")]);

        Assert.Empty(_rule.Analyze(migration, new AnalysisContext(DbProvider.Unknown(), ["users"])));
    }
}
