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

    [Fact]
    public void Analyze_IndexCreatedConcurrentlyByNpgsql_OnPostgreSql_IsSilent()
    {
        // Npgsql generates CREATE INDEX CONCURRENTLY outside the transaction for this annotation, which is
        // exactly what the rule asks for.
        MigrationInfo migration = Build.Migration(
            "008_Concurrent",
            [Build.Annotated(Build.CreateIndex("t", "IX_a", "c"), "Npgsql:CreatedConcurrently", true)]);

        Assert.Empty(_rule.Analyze(migration, Build.PostgreSql()));
    }

    [Fact]
    public void Analyze_IndexCreatedOnline_OnSqlServer_IsSilent()
    {
        MigrationInfo migration = Build.Migration(
            "009_Online",
            [Build.Annotated(Build.CreateIndex("t", "IX_b", "c"), "SqlServer:Online", true)]);

        Assert.Empty(_rule.Analyze(migration, Build.SqlServer()));
    }

    [Theory]
    [InlineData("Npgsql:CreatedConcurrently", false)]
    [InlineData("Npgsql:CreatedConcurrently", null)]
    [InlineData("SqlServer:Online", true)] // another provider's annotation: Npgsql ignores it
    public void Analyze_AnnotationNpgsqlDoesNotActOn_StillReportsError(string annotation, object? value)
    {
        MigrationInfo migration = Build.Migration(
            "010_Blocking",
            [Build.Annotated(Build.CreateIndex("t", "IX_a", "c"), annotation, value)]);

        Assert.Equal(Severity.Error, Assert.Single(_rule.Analyze(migration, Build.PostgreSql())).Severity);
    }

    [Theory]
    [InlineData("SqlServer:Online", false)]
    [InlineData("Npgsql:CreatedConcurrently", true)]
    public void Analyze_AnnotationSqlServerDoesNotActOn_StillReportsWarning(string annotation, object? value)
    {
        MigrationInfo migration = Build.Migration(
            "011_Offline",
            [Build.Annotated(Build.CreateIndex("t", "IX_b", "c"), annotation, value)]);

        Assert.Equal(Severity.Warning, Assert.Single(_rule.Analyze(migration, Build.SqlServer())).Severity);
    }

    [Fact]
    public void Analyze_OnPostgreSql_AdviceNamesBothWaysAndTheIdempotentScriptLimit()
    {
        MigrationInfo migration = Build.Migration("012_Advice", [Build.CreateIndex("t", "IX_a", "c")]);

        string? advice = Assert.Single(_rule.Analyze(migration, Build.PostgreSql())).SafeAlternative;

        Assert.Contains("CREATE INDEX CONCURRENTLY", advice);
        Assert.Contains("suppressTransaction: true", advice);
        Assert.Contains("IsCreatedConcurrently()", advice);
        Assert.Contains("--idempotent", advice);
        Assert.Contains("dotnet ef database update", advice);
        Assert.Contains("migration bundle", advice);
    }

    [Fact]
    public void Analyze_OnSqlServer_AdviceNamesTheProviderWayAndTheEdition()
    {
        MigrationInfo migration = Build.Migration("013_Advice", [Build.CreateIndex("t", "IX_b", "c")]);

        string? advice = Assert.Single(_rule.Analyze(migration, Build.SqlServer())).SafeAlternative;

        Assert.Contains("ONLINE = ON", advice);
        Assert.Contains("IsCreatedOnline()", advice);
        Assert.Contains("edition", advice);
    }
}
