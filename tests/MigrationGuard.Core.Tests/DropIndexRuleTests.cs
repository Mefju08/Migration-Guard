using MigrationGuard.Core.Tests.Support;

namespace MigrationGuard.Core.Tests;

public class DropIndexRuleTests
{
    private readonly DropIndexRule _rule = new();

    [Fact]
    public void Analyze_DropIndexOnPostgreSql_ReportsWarningWithConcurrentlyAdvice()
    {
        // "A normal DROP INDEX acquires an ACCESS EXCLUSIVE lock on the table" (PG docs). Measured: it does not
        // last longer on a larger table, so it is not an Error.
        MigrationInfo migration = Build.Migration("001_Drop", [Build.DropIndex("Orders", "IX_Orders_CustomerId")]);

        Diagnostic diagnostic = Assert.Single(_rule.Analyze(migration, Build.PostgreSql()));

        Assert.Equal(RuleIds.MC0018, diagnostic.RuleId);
        Assert.Equal(Severity.Warning, diagnostic.Severity);
        Assert.Contains("ACCESS EXCLUSIVE", diagnostic.Message);
        Assert.Contains("keeps it until the transaction ends", diagnostic.Message);
        Assert.DoesNotContain("lock is short", diagnostic.Message);
        Assert.Contains("DROP INDEX CONCURRENTLY", diagnostic.SafeAlternative);
        Assert.Contains("suppressTransaction", diagnostic.SafeAlternative);
    }

    [Fact]
    public void Analyze_DropIndexInDownOnly_IsSilent()
    {
        MigrationInfo migration = Build.Migration(
            "002_Create",
            [Build.CreateIndex("Orders", "IX_Orders_Total", "Total")],
            [Build.DropIndex("Orders", "IX_Orders_Total")]);

        Assert.Empty(_rule.Analyze(migration, Build.PostgreSql()));
    }

    [Fact]
    public void Analyze_OnSqlServer_IsSilent()
    {
        // The DROP INDEX docs describe ONLINE only for clustered drops and state no long-term locking
        // fact for the nonclustered drops EF generates — no verified fact, no rule (facts policy).
        MigrationInfo migration = Build.Migration("003_Drop", [Build.DropIndex("Orders", "IX_Orders_CustomerId")]);

        Assert.Empty(_rule.Analyze(migration, Build.SqlServer()));
    }

    [Fact]
    public void Analyze_OnMySql_IsSilent()
    {
        // Dropping an index is in-place, metadata-only and permits concurrent DML on MySQL 8.4.
        MigrationInfo migration = Build.Migration("005_Drop", [Build.DropIndex("Orders", "IX_Orders_CustomerId")]);

        Assert.Empty(_rule.Analyze(migration, Build.MySql()));
    }

    [Fact]
    public void Analyze_OnUnknownProvider_IsSilent()
    {
        MigrationInfo migration = Build.Migration("004_Drop", [Build.DropIndex("Orders", "IX_Orders_CustomerId")]);

        Assert.Empty(_rule.Analyze(migration, Build.UnknownProvider()));
    }

    private static MigrationInfo ConcurrentDrop(string? npgsqlVersion, object? value = null) =>
        new(
            "006_Drop",
            [Build.Annotated(Build.DropIndex("t", "IX_a"), "Npgsql:CreatedConcurrently", value ?? true)],
            [],
            providerPackageVersion: npgsqlVersion is null ? null : Version.Parse(npgsqlVersion));

    [Theory]
    [InlineData("11.0.0.0")]
    [InlineData("12.0.0.0")]
    public void Analyze_ConcurrentDropWithNpgsql11OrNewer_IsSilent(string npgsqlVersion)
    {
        // Npgsql EF 11 generates DROP INDEX CONCURRENTLY for the annotation.
        Assert.Empty(_rule.Analyze(ConcurrentDrop(npgsqlVersion), Build.PostgreSql()));
    }

    [Theory]
    [InlineData("8.0.11.0")]
    [InlineData("10.0.4.0")]
    [InlineData(null)]
    public void Analyze_ConcurrentDropWithOlderOrUnknownNpgsql_StillReportsWarning(string? npgsqlVersion)
    {
        // Older versions ignore the annotation and generate a plain DROP INDEX: silence would hide the lock.
        Assert.Equal(
            Severity.Warning,
            Assert.Single(_rule.Analyze(ConcurrentDrop(npgsqlVersion), Build.PostgreSql())).Severity);
    }

    [Fact]
    public void Analyze_AnnotationSetToFalseWithNpgsql11_StillReportsWarning()
    {
        Assert.Single(_rule.Analyze(ConcurrentDrop("11.0.0.0", value: false), Build.PostgreSql()));
    }

    [Fact]
    public void Analyze_PlainDropWithNpgsql11_StillReportsWarning()
    {
        var migration = new MigrationInfo(
            "007_Drop", [Build.DropIndex("t", "IX_a")], [], providerPackageVersion: new Version(11, 0, 0, 0));

        Assert.Single(_rule.Analyze(migration, Build.PostgreSql()));
    }

    [Fact]
    public void Analyze_AdviceNamesBothWaysTheNpgsqlVersionAndTheIdempotentScriptLimit()
    {
        MigrationInfo migration = Build.Migration("008_Advice", [Build.DropIndex("t", "IX_a")]);

        string? advice = Assert.Single(_rule.Analyze(migration, Build.PostgreSql())).SafeAlternative;

        Assert.Contains("DROP INDEX CONCURRENTLY", advice);
        Assert.Contains("IsCreatedConcurrently()", advice);
        Assert.Contains("Npgsql EF 11", advice);
        Assert.Contains("--idempotent", advice);
    }
}
