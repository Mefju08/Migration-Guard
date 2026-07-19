using MigrationGuard.Core.Tests.Support;

namespace MigrationGuard.Core.Tests;

public class CreateIndexRuleTests
{
    private readonly CreateIndexRule _rule = new();

    [Fact]
    public void Analyze_CreateIndex_OnPostgreSql_ReportsError()
    {
        MigrationInfo migration = Build.Migration(
            "001_IndexEmail",
            [Build.CreateIndex("Users", "IX_Users_Email", "Email")]);

        Diagnostic diagnostic = Assert.Single(_rule.Analyze(migration, Build.PostgreSql()));

        Assert.Equal(RuleIds.MC0003, diagnostic.RuleId);
        Assert.Equal(Severity.Error, diagnostic.Severity);
        Assert.Contains("IX_Users_Email", diagnostic.Message);
        Assert.Contains("CONCURRENTLY", diagnostic.SafeAlternative);
    }

    [Fact]
    public void Analyze_CreateIndex_OnMySql_IsSilent()
    {
        // "The table remains available for read and write operations while the index is being created"
        // (MySQL 8.4 InnoDB online DDL) — nothing to flag.
        MigrationInfo migration = Build.Migration(
            "005_IndexEmail",
            [Build.CreateIndex("Users", "IX_Users_Email", "Email")]);

        Assert.Empty(_rule.Analyze(migration, Build.MySql()));
    }

    [Fact]
    public void Analyze_CreateIndex_OnUnknownProvider_IsSilent()
    {
        MigrationInfo migration = Build.Migration(
            "002_IndexEmail",
            [Build.CreateIndex("Users", "IX_Users_Email", "Email")]);

        Assert.Empty(_rule.Analyze(migration, Build.UnknownProvider()));
    }

    [Fact]
    public void Analyze_IndexOnTableCreatedInSameMigration_IsSilent()
    {
        // The table is brand-new and empty within the migration — no committed rows or concurrent
        // traffic to block, so the index build is not a hazard (MC0003 new-table exemption).
        MigrationInfo migration = Build.Migration(
            "006_InitialCreate",
            [Build.CreateTable("Widgets", Build.AddColumn("Widgets", "Name")),
             Build.CreateIndex("Widgets", "IX_Widgets_Name", "Name")]);

        Assert.Empty(_rule.Analyze(migration, Build.PostgreSql()));
    }

    [Fact]
    public void Analyze_IndexOnExistingTable_StillReportsError()
    {
        // A different table is created, but the index targets a pre-existing one — still flagged.
        MigrationInfo migration = Build.Migration(
            "007_Mixed",
            [Build.CreateTable("Gadgets", Build.AddColumn("Gadgets", "Name")),
             Build.CreateIndex("Users", "IX_Users_Email", "Email")]);

        Diagnostic diagnostic = Assert.Single(_rule.Analyze(migration, Build.PostgreSql()));
        Assert.Equal(RuleIds.MC0003, diagnostic.RuleId);
    }

    [Fact]
    public void Analyze_AddColumn_IsSilent()
    {
        MigrationInfo migration = Build.Migration("003_AddAge", [Build.AddColumn("Users", "Age")]);

        Assert.Empty(_rule.Analyze(migration, Build.PostgreSql()));
    }
}
