using Microsoft.EntityFrameworkCore.Migrations.Operations;
using MigrationGuard.Core.Tests.Support;

namespace MigrationGuard.Core.Tests;

public class IrreversibleDownRuleTests
{
    private readonly IrreversibleDownRule _rule = new();

    [Fact]
    public void Analyze_UpBackfillsAndDownDrops_ReportsWarning()
    {
        MigrationInfo migration = Build.Migration(
            "001_Backfill",
            up: [Build.AddColumn("Users", "FullName"), Build.UpdateData("Users")],
            down: [Build.DropColumn("Users", "FullName")]);

        Diagnostic diagnostic = Assert.Single(_rule.Analyze(migration, Build.PostgreSql()));

        Assert.Equal(RuleIds.MC0009, diagnostic.RuleId);
        Assert.Equal(Severity.Warning, diagnostic.Severity);
    }

    [Theory]
    // Down destruction written as raw SQL must be caught the same as the typed operation.
    [InlineData("DELETE FROM \"Users\" WHERE \"FullName\" IS NULL")]
    [InlineData("DROP TABLE \"Users\"")]
    [InlineData("TRUNCATE \"Users\"")]
    public void Analyze_UpBackfillsAndDownDestroysViaRawSql_ReportsWarning(string downSql)
    {
        MigrationInfo migration = Build.Migration(
            "004_RawDown",
            up: [Build.UpdateData("Users")],
            down: [Build.Sql(downSql)]);

        Diagnostic diagnostic = Assert.Single(_rule.Analyze(migration, Build.PostgreSql()));

        Assert.Equal(RuleIds.MC0009, diagnostic.RuleId);
    }

    [Fact]
    public void Analyze_PlainAddThenDrop_IsSilent()
    {
        // Up adds a column, Down drops it, but Up ran no data backfill — acceptable, not flagged.
        MigrationInfo migration = Build.Migration(
            "002_Plain",
            up: [Build.AddColumn("Users", "Age")],
            down: [Build.DropColumn("Users", "Age")]);

        Assert.Empty(_rule.Analyze(migration, Build.PostgreSql()));
    }

    [Fact]
    public void Analyze_UpBackfillButDownDoesNotDestroy_IsSilent()
    {
        MigrationInfo migration = Build.Migration(
            "003_Reversible",
            up: [Build.UpdateData("Users")],
            down: [Build.UpdateData("Users")]);

        Assert.Empty(_rule.Analyze(migration, Build.PostgreSql()));
    }

    [Fact]
    public void Analyze_DownDropsAnotherTable_IsSilent()
    {
        // From the corpus: the backfilled table stays, Down only removes the table that Up created.
        MigrationInfo migration = Build.Migration(
            "005_AnotherTable",
            up: [Build.CreateTable("TerminationList"), Build.Sql("UPDATE [Magda].[SyncQueue] SET [Status] = 'Unknown'")],
            down: [Build.DropTable("TerminationList")]);

        Assert.Empty(_rule.Analyze(migration, Build.SqlServer()));
    }

    public static TheoryData<MigrationOperation, MigrationOperation, bool> Pairs => new()
    {
        // Backfill in Up, what Down destroys, and whether it is the backfilled data.
        { Update("Users", "FullName"), Build.DropColumn("Users", "FullName"), true },
        { Update("Users", "FullName"), Build.DropColumn("Users", "Age"), false },
        { Update("Users", "FullName"), Build.DropColumn("Orders", "FullName"), false },
        { Update("Users", "FullName"), Build.DropTable("Users"), true },
        { Update("Users", "FullName"), Build.DropTable("Orders"), false },
        // Another schema is another table, but the name of the default schema is not in the migration.
        { UpdateIn("sales", "Users", "FullName"), new DropTableOperation { Name = "Users", Schema = "archive" }, false },
        { Update("Users", "FullName"), new DropTableOperation { Name = "Users", Schema = "archive" }, true },
        { Update("Users", "FullName"), Build.DeleteData("Users"), true },
        { Update("Users", "FullName"), Build.DeleteData("Orders"), false },
        { Update("Users", "FullName"), Build.Sql("DELETE FROM \"Orders\""), false },
        { Build.Sql("UPDATE \"Users\" SET \"FullName\" = 'x'"), Build.DropColumn("Users", "FullName"), true },
        { Build.Sql("UPDATE users SET fullname = 'x'"), Build.DropColumn("Users", "FullName"), true },
        { Build.Sql("UPDATE \"Users\" SET \"FullName\" = 'x'"), Build.DropColumn("Users", "Name"), false },
        { Build.Sql("UPDATE \"Users\" SET \"FullName\" = 'x'"), Build.DropColumn("User", "FullName"), false },
        { Build.Sql("UPDATE \"Users\" SET \"FullName\" = 'x'"), Build.DropTable("Users"), true },
        // Two raw statements: no names to compare without parsing SQL (SPEC §8).
        { Build.Sql("UPDATE \"Users\" SET \"FullName\" = 'x'"), Build.Sql("DELETE FROM \"Orders\""), true },
    };

    [Theory]
    [MemberData(nameof(Pairs))]
    public void Analyze_ReportsOnlyWhenDownDestroysTheBackfilledData(
        MigrationOperation backfill, MigrationOperation destroys, bool reported)
    {
        MigrationInfo migration = Build.Migration("006_Pair", up: [backfill], down: [destroys]);

        Assert.Equal(reported, _rule.Analyze(migration, Build.PostgreSql()).Any());
    }

    [Fact]
    public void Analyze_OnlyTheSecondBackfillIsDestroyed_PointsAtIt()
    {
        UpdateDataOperation first = Update("Orders", "Total");
        UpdateDataOperation second = Update("Users", "FullName");
        var migration = new MigrationInfo(
            "007_Second",
            [first, second],
            [Build.DropColumn("Users", "FullName")],
            operationLocations: new Dictionary<MigrationOperation, SourceLocation>
            {
                [first] = new("Second.cs", 10),
                [second] = new("Second.cs", 11),
            });

        Diagnostic diagnostic = Assert.Single(_rule.Analyze(migration, Build.PostgreSql()));

        Assert.Equal(11, diagnostic.Location?.Line);
    }

    public static TheoryData<MigrationOperation> Renames =>
    [
        Build.RenameColumn("Users", "Temporary", "FullName"),
        Build.Sql("ALTER TABLE \"Users\" RENAME COLUMN \"Temporary\" TO \"FullName\""),
        Build.Sql("EXEC sp_rename 'Users.Temporary', 'FullName', 'COLUMN'"),
    ];

    [Theory]
    [MemberData(nameof(Renames))]
    public void Analyze_MigrationAlsoRenames_StillReports(MigrationOperation rename)
    {
        // The names in Up and Down are then names of different moments, so they cannot be compared.
        MigrationInfo migration = Build.Migration(
            "008_Renames",
            up: [Update("Users", "Temporary"), rename],
            down: [Build.DropColumn("Users", "FullName")]);

        Assert.Single(_rule.Analyze(migration, Build.PostgreSql()));
    }

    private static UpdateDataOperation Update(string table, params string[] columns) => UpdateIn(null, table, columns);

    private static UpdateDataOperation UpdateIn(string? schema, string table, params string[] columns) =>
        new() { Schema = schema, Table = table, Columns = columns };
}
