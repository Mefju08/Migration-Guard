using Microsoft.EntityFrameworkCore.Migrations.Operations;
using MigrationGuard.Core.Release;
using MigrationGuard.Core.Tests.Support;

namespace MigrationGuard.Core.Tests;

/// <summary>Which required columns a new version leaves in the database without a value for its new rows (MC0019).</summary>
public class LeftBehindFinderTests
{
    private const string Initial = "1_Initial";
    private const string StopUsingBio = "2_StopUsingBio";

    private static readonly ProviderProfile PostgreSql = DbProvider.PostgreSql(18);
    private static readonly ProviderProfile SqlServer = DbProvider.SqlServer(2022);
    private static readonly ProviderProfile MySql = DbProvider.MySql(8);

    private readonly List<MigrationInfo> _migrations = [];
    private readonly Dictionary<string, ModelTable[]> _models = [];
    private readonly HashSet<string> _history = [];
    private readonly HashSet<string> _unreadable = [];
    private readonly List<string> _read = [];
    private ModelTable[]? _snapshot;

    public static TheoryData<string> Providers => ["PostgreSQL", "SQL Server", "MySQL"];

    // What is reported -------------------------------------------------------

    [Theory]
    [MemberData(nameof(Providers))]
    public void RequiredColumnWithoutADefault_RejectsNewRows(string provider)
    {
        Released(Initial, [Users("Id", "Bio!")], CreateUsers(Bio()));
        New(StopUsingBio, [Users("Id")]);

        Assert.Equal([new ColumnLeftBehind(StopUsingBio, "Users", "Bio", null)], Found(Profile(provider)));
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public void MadeNullable_TheOldVersionCannotReadNewRows(string provider)
    {
        AlterColumnOperation nullable = Alter(nullable: true);
        Released(Initial, [Users("Id", "Bio!")], CreateUsers(Bio()));
        New(StopUsingBio, [Users("Id")], nullable);

        Assert.Equal([new ColumnLeftBehind(StopUsingBio, "Users", "Bio", nullable)], Found(Profile(provider)));
    }

    [Fact]
    public void WholeHistoryIsNew_NamesTheMigrationThatStoppedMappingIt()
    {
        New(Initial, [Users("Id", "Bio!", "Name!")], CreateUsers(Bio(), Column("Name", hasDefault: false)));
        New(StopUsingBio, [Users("Id", "Name!")]);
        New("3_Other", [Users("Id", "Name!")]);

        Assert.Equal([new ColumnLeftBehind(StopUsingBio, "Users", "Bio", null)], Found());
    }

    [Fact]
    public void OperationWithoutTheSchemaOfTheModel_IsReportedOnce()
    {
        ModelTable[] withBio = [Users("Id", "Bio!") with { Schema = "dbo" }];
        CreateTableOperation create = CreateUsers(Bio());
        create.Schema = "dbo";
        New(Initial, withBio, create);
        New("1a_Widen", withBio, Alter());
        New(StopUsingBio, [Users("Id") with { Schema = "dbo" }]);

        Assert.Equal([new ColumnLeftBehind(StopUsingBio, "Users", "Bio", null)], Found());
    }

    /// <summary>Two contexts in one assembly, whose migrations do not say to which one they belong.</summary>
    [Fact]
    public void TwoMigrationsWithOneId_DoNotStopTheAnalysis()
    {
        Released(Initial, [Users("Id", "Bio!")], CreateUsers(Bio()));
        New(StopUsingBio, [Users("Id")]);
        New(StopUsingBio, null);
        _snapshot = [Users("Id")];

        Assert.Equal([new ColumnLeftBehind(StopUsingBio, "Users", "Bio", null)], Found());
    }

    [Fact]
    public void RenamedInHistory_IsFoundUnderItsLastName()
    {
        Released(Initial, [new ModelTable("app", "People", ["Person"], [new ModelColumn("Text", ["Text"], true)])], new CreateTableOperation
        {
            Schema = "app",
            Name = "People",
            Columns = { new AddColumnOperation { Schema = "app", Table = "People", Name = "Text", ClrType = typeof(string) } },
        });
        Released(
            "2_Rename",
            [Users("Id", "Bio!")],
            new RenameColumnOperation { Schema = "app", Table = "People", Name = "Text", NewName = "Bio" },
            new RenameTableOperation { Schema = "app", Name = "People", NewName = "Users" });
        New("3_StopUsingBio", [Users("Id")]);

        Assert.Equal([new ColumnLeftBehind("3_StopUsingBio", "Users", "Bio", null)], Found());
    }

    [Fact]
    public void RenamedLaterInTheSameSeries_IsStillLeftBehind()
    {
        Released(Initial, [Users("Id", "Bio!")], CreateUsers(Bio()));
        New(StopUsingBio, [Users("Id")]);
        New("3_Rename", [Users("Id")], Build.RenameColumn("Users", "Bio", "OldBio"));

        Assert.Equal([new ColumnLeftBehind(StopUsingBio, "Users", "Bio", null)], Found());
    }

    [Fact]
    public void AfterAMerge_TheLastMigrationThatTookItOutOfTheModelCounts()
    {
        // 3_OtherBranch was scaffolded without the migration before it.
        Released(Initial, [Users("Id")], CreateUsers());
        New("2_AddBio", [Users("Id", "Bio!")], Build.AddColumn("Users", "Bio"), Alter());
        New("3_OtherBranch", [Users("Id")]);
        New("4_Realign", [Users("Id", "Bio!")]);
        New("5_StopUsingBio", [Users("Id")]);

        Assert.Equal([new ColumnLeftBehind("5_StopUsingBio", "Users", "Bio", null)], Found(SqlServer));
    }

    [Fact]
    public void LaterMigrationIsHistory_DoesNotHideIt()
    {
        // A branch that is merged late: the released migration is newer, and its model still has the column.
        Released(Initial, [Users("Id", "Bio!")], CreateUsers(Bio()));
        New(StopUsingBio, [Users("Id")]);
        Released("3_Released", [Users("Id", "Bio!")]);
        _snapshot = [Users("Id")];

        Assert.Equal([new ColumnLeftBehind(StopUsingBio, "Users", "Bio", null)], Found());
    }

    // The default in the database -------------------------------------------

    [Theory]
    [MemberData(nameof(Providers))]
    public void GivenADefault_IsFine(string provider)
    {
        Released(Initial, [Users("Id", "Bio!")], CreateUsers(Bio()));
        New(StopUsingBio, [Users("Id")], Alter(defaultValue: ""));
        AssertSilent(Profile(provider));
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public void DefaultFromTheMigrationThatAddedIt_IsFine(string provider)
    {
        Released(Initial, [Users("Id")], CreateUsers());
        Released("2_AddBio", [Users("Id", "Bio!")], Column("Bio", hasDefault: true));
        New("3_StopUsingBio", [Users("Id")]);
        AssertSilent(Profile(provider));
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public void DefaultFromALaterMigration_IsFine(string provider)
    {
        Released(Initial, [Users("Id", "Bio!")], CreateUsers(Bio()));
        New(StopUsingBio, [Users("Id")]);
        New("3_AddDefault", [Users("Id")], Alter(defaultValue: ""));
        AssertSilent(Profile(provider));
    }

    public static TheoryData<string, ColumnOperation> FilledByTheDatabase => new()
    {
        { "PostgreSQL", new AddColumnOperation { DefaultValueSql = "now()" } },
        { "PostgreSQL", new AddColumnOperation { ComputedColumnSql = "1 + 1" } },
        { "PostgreSQL", new AddColumnOperation { IsRowVersion = true } },
        { "PostgreSQL", Build.Annotated(new AddColumnOperation(), "Npgsql:ValueGenerationStrategy", "IdentityByDefaultColumn") },
        { "SQL Server", Build.Annotated(new AddColumnOperation(), "SqlServer:Identity", "1, 1") },
        { "MySQL", Build.Annotated(new AddColumnOperation(), "MySql:ValueGenerationStrategy", "IdentityColumn") },
        // Measured: the first value of the type is stored.
        { "MySQL", new AddColumnOperation { ColumnType = "enum('text','other')" } },
        { "SQL Server", Build.Annotated(new AlterColumnOperation(), "SqlServer:Identity", "1, 1") },
    };

    [Theory]
    [MemberData(nameof(FilledByTheDatabase))]
    public void ValueFromTheDatabase_IsFine(string provider, ColumnOperation definition)
    {
        (definition.Table, definition.Name, definition.ClrType) = ("Users", "Bio", typeof(int));
        Released(Initial, [Users("Id", "Bio!")], CreateUsers(Bio()), definition);
        New(StopUsingBio, [Users("Id")]);
        AssertSilent(Profile(provider));
    }

    [Theory]
    [InlineData("PostgreSQL", true)]
    [InlineData("SQL Server", false)]
    [InlineData("MySQL", false)]
    public void AlterColumnThatDoesNotRepeatTheDefault_KeepsItOnlyOnPostgreSql(string provider, bool isKept)
    {
        Released(Initial, [Users("Id")], CreateUsers());
        Released("2_AddBio", [Users("Id", "Bio!")], Column("Bio", hasDefault: true));
        Released("3_LongerBio", [Users("Id", "Bio!")], Alter());
        New("4_StopUsingBio", [Users("Id")]);

        Assert.Equal(isKept ? 0 : 1, Found(Profile(provider)).Count);
    }

    [Fact]
    public void AlterColumnThatRemovesTheDefault_IsSeenOnPostgreSql()
    {
        AlterColumnOperation withoutDefault = Alter();
        withoutDefault.OldColumn.DefaultValue = "";
        Released(Initial, [Users("Id")], CreateUsers());
        Released("2_AddBio", [Users("Id", "Bio!")], Column("Bio", hasDefault: true));
        New("3_StopUsingBio", [Users("Id")], withoutDefault);

        Assert.Equal([new ColumnLeftBehind("3_StopUsingBio", "Users", "Bio", null)], Found());
    }

    [Fact]
    public void MadeNullableButItKeepsItsDefault_IsFineOnPostgreSql()
    {
        Released(Initial, [Users("Id")], CreateUsers());
        Released("2_AddBio", [Users("Id", "Bio!")], Column("Bio", hasDefault: true));
        New("3_StopUsingBio", [Users("Id")], Alter(nullable: true));

        AssertSilent(PostgreSql);
        Assert.Single(Found(SqlServer));
    }

    // When it is not left behind ---------------------------------------------

    [Fact]
    public void SnapshotStillMapsIt_IsATraceOfAMerge()
    {
        Released(Initial, [Users("Id", "Bio!")], CreateUsers(Bio()));
        New("2_OtherBranch", [Users("Id")]);
        _snapshot = [Users("Id", "Bio!")];
        AssertSilent();
    }

    [Fact]
    public void WasOptional_IsFine()
    {
        Released(Initial, [Users("Id", "Bio")], CreateUsers(Column("Bio", hasDefault: false, nullable: true)));
        New(StopUsingBio, [Users("Id")]);
        AssertSilent();
    }

    [Fact]
    public void BecameOptionalInAnEarlierMigration_IsFine()
    {
        Released(Initial, [Users("Id", "Bio!")], CreateUsers(Bio()));
        New("2_BioIsOptional", [Users("Id", "Bio")], Alter(nullable: true));
        New("3_StopUsingBio", [Users("Id")]);
        AssertSilent();
    }

    public static TheoryData<MigrationOperation[]> Drops => new()
    {
        new MigrationOperation[] { Build.DropColumn("Users", "Bio") },
        new MigrationOperation[] { Build.RenameColumn("Users", "Bio", "OldBio"), Build.DropColumn("Users", "OldBio") },
        new MigrationOperation[] { Build.RenameTable("Users", "People"), Build.DropColumn("People", "Bio") },
    };

    [Theory]
    [MemberData(nameof(Drops))]
    public void DroppedInTheSameSeries_IsLeftToMc0001(MigrationOperation[] operations)
    {
        Released(Initial, [Users("Id", "Bio!")], CreateUsers(Bio()));
        New(StopUsingBio, [Users("Id")]);
        New("3_DropBio", [Users("Id")], operations);
        AssertSilent();
    }

    [Fact]
    public void WholeTableIsNoLongerMapped_NobodyInsertsRows()
    {
        Released(Initial, [Users("Id", "Bio!")], CreateUsers(Bio()));
        New("2_StopUsingUsers", []);
        AssertSilent();
    }

    [Fact]
    public void StoppedInAMigrationThatIsNotJudged_IsHistory()
    {
        New(Initial, [Users("Id", "Bio!")], CreateUsers(Bio()));
        Released(StopUsingBio, [Users("Id")]);
        New("3_Other", [Users("Id")]);
        AssertSilent();
    }

    [Fact]
    public void ColumnThatNoModelHadIsNotThatOfAProperty()
    {
        Released(Initial, [Users("Id")], CreateUsers());
        New("2_ByHand", [Users("Id")], Bio());
        AssertSilent();
    }

    // What cannot be known ----------------------------------------------------

    [Theory]
    [InlineData("ALTER TABLE \"Users\" ALTER COLUMN \"Bio\" SET DEFAULT ''", true)]
    [InlineData("UPDATE \"Users\" SET \"Bio\" = ''", false)]
    [InlineData("ALTER TABLE \"Users\" ALTER COLUMN \"Name\" SET DEFAULT ''", false)]
    public void RawSqlAfterTheDefinition_MayHaveChangedIt(string sql, bool isDoubt)
    {
        Released(Initial, [Users("Id", "Bio!")], CreateUsers(Bio()));
        New(StopUsingBio, [Users("Id")], Build.Sql(sql));

        ColumnsLeftBehind result = Find();

        Assert.Equal(isDoubt ? 0 : 1, result.Columns.Count);
        Assert.Equal(
            isDoubt
                ? ["MC0019 could not judge column \"Bio\" of \"Users\", which 2_StopUsingBio no longer maps: the raw SQL of 2_StopUsingBio " +
                   "mentions it. Check that the database has a default for it."]
                : [],
            result.Notes);
    }

    [Fact]
    public void RawSqlBeforeTheDefinition_DoesNotMatter()
    {
        Released(Initial, [Users("Id")], CreateUsers(), Build.Sql("DROP VIEW IF EXISTS Bio"));
        Released("2_AddBio", [Users("Id", "Bio!")], Bio());
        New("3_StopUsingBio", [Users("Id")]);
        Assert.Single(Found());
    }

    [Fact]
    public void UnknownOperationAfterTheDefinition_IsADoubt()
    {
        Released(Initial, [Users("Id", "Bio!")], CreateUsers(Bio()));
        New(StopUsingBio, [Users("Id")], new SetDefaultOperation());
        AssertDoubt("SetDefaultOperation in 2_StopUsingBio may have changed it");
    }

    [Fact]
    public void DefaultBeforeADoubt_StaysSilentWithoutANote()
    {
        Released(Initial, [Users("Id", "Bio!")], CreateUsers(Bio()));
        New(StopUsingBio, [Users("Id")], Alter(defaultValue: ""), Build.Sql("CREATE VIEW v AS SELECT \"Bio\" FROM \"Users\""));
        AssertSilent();
    }

    [Fact]
    public void HistoryThatCannotBeRead_IsADoubt()
    {
        Released(Initial, [Users("Id", "Bio!")], CreateUsers(Bio()));
        New(StopUsingBio, [Users("Id")]);
        _unreadable.Add(Initial);
        AssertDoubt("the migration 1_Initial could not be read: no migration");
    }

    [Fact]
    public void ColumnThatNoMigrationCreates_IsADoubt()
    {
        Released(Initial, [Users("Id", "Bio!")]);
        New(StopUsingBio, [Users("Id")]);
        AssertDoubt("no migration creates it");
    }

    [Fact]
    public void ModelBetweenThatCannotBeRead_IsADoubt()
    {
        New(Initial, [Users("Id", "Bio!")], CreateUsers(Bio()));
        New("2_Unknown", null);
        New("3_StopUsingBio", [Users("Id")]);

        ColumnsLeftBehind result = Find();

        Assert.Empty(result.Columns);
        Assert.Equal(
            ["MC0019 could not judge column \"Bio\" of \"Users\": the model of 2_Unknown could not be read: no model. " +
             "Check that the database has a default for it."],
            result.Notes);
    }

    [Fact]
    public void SnapshotThatCannotBeRead_StopsTheRuleWithANote()
    {
        Released(Initial, [Users("Id", "Bio!")], CreateUsers(Bio()));
        New(StopUsingBio, null);

        ColumnsLeftBehind result = Find();

        Assert.Empty(result.Columns);
        Assert.Equal(["MC0019 did not run: the model snapshot could not be read: no model."], result.Notes);
    }

    [Fact]
    public void PreviousModelThatCannotBeRead_StopsTheRuleWithANote()
    {
        Released(Initial, null, CreateUsers(Bio()));
        New(StopUsingBio, [Users("Id")]);

        Assert.Equal(["MC0019 did not run: the model of 1_Initial could not be read: no model."], Find().Notes);
    }

    // How much is read ---------------------------------------------------------

    [Fact]
    public void NothingToJudge_ReadsNothing()
    {
        Released(Initial, [Users("Id", "Bio!")], CreateUsers(Bio()));
        AssertSilent();
        Assert.Empty(_read);
    }

    [Fact]
    public void NoColumnLeftTheModel_ReadsOnlyTwoModels()
    {
        // Building one takes some 50 ms in a large project, and the history can need what is no longer there.
        Released(Initial, [Users("Id", "Bio!")], CreateUsers(Bio()));
        Released("2_Other", [Users("Id", "Bio!")]);
        New("3_AddName", [Users("Id", "Bio!", "Name!")], Column("Name", hasDefault: true));
        New("4_Other", [Users("Id", "Bio!", "Name!")]);
        AssertSilent();
        Assert.Equal(["snapshot", "model of 2_Other"], _read);
    }

    private sealed class SetDefaultOperation : MigrationOperation;

    private static ProviderProfile Profile(string name) =>
        new[] { PostgreSql, SqlServer, MySql }.Single(provider => provider.DisplayName == name);

    /// <param name="columns">Required ones end with an exclamation mark.</param>
    private static ModelTable Users(params string[] columns) => new(
        null, "Users", ["User"], [.. columns.Select(column => new ModelColumn(column.TrimEnd('!'), [column.TrimEnd('!')], column.EndsWith('!')))]);

    private static CreateTableOperation CreateUsers(params AddColumnOperation[] columns) => Build.CreateTable("Users", columns);

    private static AddColumnOperation Bio() => Column("Bio", hasDefault: false);

    private static AddColumnOperation Column(string name, bool hasDefault, bool nullable = false) => new()
    {
        Table = "Users",
        Name = name,
        ClrType = typeof(string),
        IsNullable = nullable,
        DefaultValue = hasDefault ? "" : null,
    };

    private static AlterColumnOperation Alter(bool nullable = false, string? defaultValue = null) => new()
    {
        Table = "Users",
        Name = "Bio",
        ClrType = typeof(string),
        IsNullable = nullable,
        DefaultValue = defaultValue,
        OldColumn = new AddColumnOperation { ClrType = typeof(string) },
    };

    /// <param name="model">Null when it cannot be read.</param>
    private void Released(string id, ModelTable[]? model, params MigrationOperation[] operations)
    {
        New(id, model, operations);
        _history.Add(id);
    }

    /// <summary>A migration that is judged. The last one also gives the snapshot.</summary>
    private void New(string id, ModelTable[]? model, params MigrationOperation[] operations)
    {
        _migrations.Add(Build.Migration(id, operations));
        _snapshot = model;
        if (model is not null)
            _models.Add(id, model);
    }

    private ColumnsLeftBehind Find(ProviderProfile? provider = null) => new LeftBehindFinder(
        provider ?? PostgreSql,
        _migrations.Select(migration => migration.Id),
        [.. _migrations.Where(migration => !_history.Contains(migration.Id))],
        () => Read("snapshot", _snapshot, "no model"),
        id => Read($"model of {id}", _models.GetValueOrDefault(id), "no model"),
        id => Read(id, _unreadable.Contains(id) ? null : _migrations.Single(migration => migration.Id == id), "no migration")).Find();

    private T Read<T>(string what, T? value, string problem) where T : class
    {
        _read.Add(what);
        return value ?? throw new InvalidOperationException(problem);
    }

    private IReadOnlyList<ColumnLeftBehind> Found(ProviderProfile? provider = null)
    {
        ColumnsLeftBehind result = Find(provider);
        Assert.Empty(result.Notes);
        return result.Columns;
    }

    private void AssertSilent(ProviderProfile? provider = null) => Assert.Empty(Found(provider));

    private void AssertDoubt(string reason)
    {
        ColumnsLeftBehind result = Find();
        Assert.Empty(result.Columns);
        Assert.Equal(
            [$"MC0019 could not judge column \"Bio\" of \"Users\", which 2_StopUsingBio no longer maps: {reason}. " +
             "Check that the database has a default for it."],
            result.Notes);
    }
}
