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
        // From the corpus: objects that hold no data. CASCADE can take a column with it.
        { Update("Users", "FullName"), Build.Sql("DROP VIEW \"Users\""), false },
        { Build.Sql("UPDATE \"Users\" SET \"FullName\" = 'x'"), Build.Sql("DROP TRIGGER IF EXISTS t ON \"Users\"; DROP MATERIALIZED VIEW v"), false },
        { Build.Sql("UPDATE \"Users\" SET \"FullName\" = 'x'"), Build.Sql("DROP TYPE kind CASCADE"), true },
        { Build.Sql("UPDATE \"Users\" SET \"FullName\" = 'x'"), Build.Sql("DROP VIEW v; DROP SCHEMA s"), true },
        // T-SQL needs no semicolon between statements.
        { Build.Sql("UPDATE Users SET FullName = 'x'"), Build.Sql("DROP INDEX i ON Users\nDROP TABLE Users"), true },
        { Build.Sql("UPDATE Users SET FullName = 'x'"), Build.Sql("DROP INDEX i ON Users\nALTER TABLE Users DROP COLUMN FullName"), true },
        // From the corpus: Up inserts one row and changes another, Down deletes the inserted one.
        { UpdateRow("Kinds", 1), DeleteRow("Kinds", 2), false },
        { UpdateRow("Kinds", 1), DeleteRow("Kinds", 1), true },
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

    [Fact]
    public void Analyze_TypedRenames_AreFollowed()
    {
        // From the corpus: Up keeps the old key under another name and fills a new column. Down drops the old one.
        MigrationOperation[] up =
        [
            Build.RenameColumn("Users", "Id", "OldId"), Build.AddColumn("Users", "Id"), Update("Users", "Id"),
            Build.RenameTable("Users", "People"),
        ];

        Assert.Empty(Analyze(up, Build.DropColumn("People", "OldId")));
        Assert.Single(Analyze(up, Build.DropColumn("People", "Id")));
        Assert.Single(Analyze(up, Build.RenameTable("People", "Users"), Build.DropColumn("Users", "Id")));
        Assert.Single(Analyze(up, Build.RenameColumn("People", "Id", "Key"), Build.DropColumn("People", "Key")));
        Assert.Empty(Analyze(up, Build.DropColumn("Users", "Id")));
    }

    [Fact]
    public void Analyze_RawBackfillBeforeARename_ComparesTheNameOfThatMoment()
    {
        MigrationOperation[] up =
        [
            Build.AddColumn("Users", "Temporary"), Build.Sql("UPDATE Users SET Temporary = 1"),
            Build.RenameColumn("Users", "Temporary", "FullName"),
        ];

        Assert.Equal(Severity.Warning, Assert.Single(Analyze(up, Build.DropColumn("Users", "FullName"))).Severity);
        Assert.Empty(Analyze(up, Build.DropColumn("Users", "Name")));
    }

    [Fact]
    public void Analyze_UpdateOfAnotherColumnBeforeARenameToItsName_IsFollowed() =>
        Assert.Single(Analyze(
            [Update("Users", "Temporary"), Build.RenameColumn("Users", "Temporary", "FullName")], Build.DropColumn("Users", "FullName")));

    [Theory]
    [InlineData(false, false, false)] // from the corpus: the seed data repeats the default of the new column
    [InlineData(null, false, false)]
    [InlineData(true, false, true)]
    [InlineData(true, null, true)]
    [InlineData(null, null, false)]
    public void Analyze_UpdateWithWhatTheNewColumnHoldsAnyway_IsNoBackfill(bool? value, bool? defaultValue, bool reported)
    {
        AddColumnOperation column = Build.AddColumn("Users", "IsActive");
        column.DefaultValue = defaultValue;
        UpdateDataOperation update = Update("Users", "IsActive");
        update.Values = new object?[,] { { value } };

        Assert.Equal(reported, Analyze([column, update], Build.DropColumn("Users", "IsActive")).Length == 1);
        // A column that existed before held something else.
        Assert.Single(Analyze([update], Build.DropColumn("Users", "IsActive")));
    }

    [Fact]
    public void Analyze_UpdateInTheBodyOfAProcedure_IsNoBackfill()
    {
        const string procedure = "CREATE PROCEDURE dbo.Fill AS BEGIN SET NOCOUNT ON; UPDATE dbo.Users SET FullName = 'x'; END";
        MigrationInfo migration = Build.Migration(
            "010_Body", up: [Build.AddColumn("Users", "FullName"), Build.Sql(procedure)], down: [Build.DropColumn("Users", "FullName")]);

        Assert.Empty(_rule.Analyze(migration, Build.SqlServer()));
    }

    public static TheoryData<MigrationOperation[], MigrationOperation[], Severity> Severities => new()
    {
        { [Update("Users", "FullName")], [Build.DropColumn("Users", "FullName")], Severity.Warning },
        { [Update("Users", "FullName")], [Build.DropTable("Users")], Severity.Warning },
        { [Build.AddColumn("Users", "FullName"), Build.Sql("UPDATE users SET fullname = 'x'")], [Build.DropColumn("Users", "FullName")], Severity.Warning },
        // From the corpus: Down copies the values back before it drops the column.
        {
            [Build.AddColumn("Users", "FullName"), Build.Sql("UPDATE Users SET FullName = Name")],
            [Build.AddColumn("Users", "Name"), Build.Sql("UPDATE Users SET Name = FullName"), Build.DropColumn("Users", "FullName")],
            Severity.Info
        },
        // The text may only read the column.
        { [Build.Sql("UPDATE Users SET FullName = 'x'")], [Build.DropColumn("Users", "FullName")], Severity.Info },
        { [Build.Sql("UPDATE Users SET FullName = 'x'")], [Build.Sql("DELETE FROM Users WHERE Id = 7")], Severity.Info },
        { [Update("Users", "FullName")], [Build.Sql("DELETE FROM Users WHERE Id = 7")], Severity.Info },
        { [Build.Sql("UPDATE Users SET FullName = 'x'")], [Build.DeleteData("Users")], Severity.Info },
        { [Update("Users", "Temporary"), Build.Sql("EXEC sp_rename 'Users.Temporary', 'FullName'")], [Build.DropColumn("Users", "FullName")], Severity.Info },
    };

    [Theory]
    [MemberData(nameof(Severities))]
    public void Analyze_IsAWarningOnlyWhenTheOperationsProveTheLoss(MigrationOperation[] up, MigrationOperation[] down, Severity expected)
    {
        Diagnostic diagnostic = Assert.Single(Analyze(up, down));

        Assert.Equal(expected, diagnostic.Severity);
        Assert.Equal(expected == Severity.Info, diagnostic.Message.Contains("does not parse SQL", StringComparison.Ordinal));
    }

    [Fact]
    public void Analyze_CertainAndUncertainBackfill_ReportsTheCertainOne()
    {
        SqlOperation uncertain = Build.Sql("UPDATE Users SET Kind = 1");
        UpdateDataOperation certain = Update("Users", "FullName");
        var migration = new MigrationInfo(
            "011_Both",
            [uncertain, certain],
            [Build.DropColumn("Users", "Kind"), Build.DropColumn("Users", "FullName")],
            operationLocations: new Dictionary<MigrationOperation, SourceLocation> { [uncertain] = new("Both.cs", 10), [certain] = new("Both.cs", 11) });

        Diagnostic diagnostic = Assert.Single(_rule.Analyze(migration, Build.PostgreSql()));

        Assert.Equal(Severity.Warning, diagnostic.Severity);
        Assert.Equal(11, diagnostic.Location?.Line);
    }

    private Diagnostic[] Analyze(MigrationOperation[] up, params MigrationOperation[] down) =>
        [.. _rule.Analyze(Build.Migration("009_Data", up, down), Build.PostgreSql())];

    private static UpdateDataOperation UpdateRow(string table, int key) => new()
    {
        Table = table,
        KeyColumns = ["Id"],
        KeyValues = new object?[,] { { key } },
        Columns = ["Name"],
        Values = new object?[,] { { "x" } },
    };

    private static DeleteDataOperation DeleteRow(string table, int key) =>
        new() { Table = table, KeyColumns = ["Id"], KeyValues = new object?[,] { { key } } };

    private static UpdateDataOperation Update(string table, params string[] columns) => UpdateIn(null, table, columns);

    private static UpdateDataOperation UpdateIn(string? schema, string table, params string[] columns) =>
        new() { Schema = schema, Table = table, Columns = columns };
}
