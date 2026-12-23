using Microsoft.EntityFrameworkCore.Migrations.Operations;
using MigrationGuard.Core.Release;
using MigrationGuard.Core.Tests.Support;

namespace MigrationGuard.Core.Tests;

/// <summary>What the models, the raw SQL and the sources of a release say about a dropped or renamed object (ADR-007).</summary>
public class ReleaseComparerTests
{
    private const string Released = "2_Released";

    private readonly Dictionary<string, ModelTable[]> _models = [];
    private readonly List<MigrationInfo> _released = [];
    private readonly List<MigrationInfo> _new = [];
    private readonly HashSet<string> _skipped = [];
    private readonly HashSet<string> _unreadable = [];
    private readonly List<string> _mentioned = [];
    private readonly List<string> _unreadFiles = [];
    private readonly List<string[]> _searched = [];

    // Names ------------------------------------------------------------------

    [Fact]
    public void ColumnIsMapped()
    {
        Release(Released, [Orders("Total")]);
        AssertUse(ReleaseVerdict.StillMapped, "Release v1 still maps it.", New(Build.DropColumn("Orders", "Total")));
        Assert.Empty(_searched);
    }

    [Theory]
    [InlineData("orders", "TOTAL", null, null)]
    [InlineData("Orders", "Total", null, "app")]
    [InlineData("Orders", "Total", "app", null)]
    public void CaseAndAMissingSchema_DoNotHideTheObject(string table, string column, string? schema, string? modelSchema)
    {
        Release(Released, [Orders("Total") with { Schema = modelSchema }]);
        AssertVerdict(ReleaseVerdict.StillMapped, New(new DropColumnOperation { Schema = schema, Table = table, Name = column }));
    }

    [Fact]
    public void TableInAnotherSchema_IsAnotherTable()
    {
        Release("1_Initial", [Orders("Total") with { Schema = "old" }]);
        Release(Released, [Orders("Total") with { Schema = "app" }]);
        AssertVerdict(ReleaseVerdict.NotUsed, New(new DropTableOperation { Schema = "old", Name = "Orders" }));
    }

    [Fact]
    public void RenamedAndDroppedAfterTheRelease_BothBreakIt()
    {
        Release(Released, [Orders("Total")]);
        MigrationOperation rename = New(Build.RenameColumn("Orders", "Total", "Amount"));
        MigrationOperation renameTable = New(Build.RenameTable("Orders", "Sales"));
        MigrationOperation drop = New(Build.DropColumn("Sales", "Amount"));

        AssertVerdict(ReleaseVerdict.StillMapped, rename);
        AssertVerdict(ReleaseVerdict.StillMapped, renameTable);
        AssertUse(ReleaseVerdict.StillMapped, "Release v1 still maps it as column \"Total\" of \"Orders\".", drop);
    }

    [Fact]
    public void RenameInTheSameMigration_IsFollowed()
    {
        Release(Released, [Orders("Total")]);
        MigrationOperation[] operations = [Build.RenameTable("Orders", "Sales"), Build.DropTable("Sales")];
        _new.Add(Build.Migration("3_New", operations));
        AssertUse(ReleaseVerdict.StillMapped, "Release v1 still maps it as table \"Orders\".", operations[1]);
    }

    [Fact]
    public void RenameThatMayBeOfAnotherTable_KeepsBothNames()
    {
        // The drop does not name a schema, so the rename in "old" may or may not be of the same table.
        Release(Released, [Orders("Amount") with { Schema = "app" }]);
        New(new RenameColumnOperation { Schema = "old", Table = "Orders", Name = "Total", NewName = "Amount" });
        AssertVerdict(ReleaseVerdict.StillMapped, New(Build.DropColumn("Orders", "Amount")));
    }

    [Fact]
    public void RenameInASkippedMigration_IsFollowed()
    {
        Release(Released, [Orders("Total")]);
        _skipped.Add("3_New");
        MigrationOperation rename = New(Build.RenameColumn("Orders", "Total", "Amount"));
        MigrationOperation drop = New(Build.DropColumn("Orders", "Amount"));

        IReadOnlyDictionary<MigrationOperation, ReleaseUse> uses = Compare();

        Assert.Equal(ReleaseVerdict.StillMapped, uses[drop].Verdict);
        Assert.DoesNotContain(rename, uses.Keys);
    }

    [Fact]
    public void TableMovedToAnotherSchema_IsFollowed()
    {
        Release("1_Initial", [Orders("Total") with { Schema = "app" }]);
        Release(Released, [new ModelTable("old", "Orders", ["OldOrder"], [])]);
        New(new RenameTableOperation { Schema = "app", Name = "Orders", NewSchema = "archive", NewName = "Orders" });
        AssertVerdict(ReleaseVerdict.NotUsed, New(new DropTableOperation { Schema = "archive", Name = "Orders" }));
    }

    // Objects the release does not map --------------------------------------

    [Fact]
    public void ColumnLeftTheModelBeforeTheRelease()
    {
        Release("1_Initial", [Orders("Id", "Total")]);
        Release("2_StopUsingTotal", [Orders("Id")]);
        Release("3_Later", [Orders("Id")]);
        AssertUse(
            ReleaseVerdict.NotUsed,
            "Release v1 has not mapped it since 2_StopUsingTotal, and nothing in it mentions the name.",
            New(Build.DropColumn("Orders", "Total")));
        Assert.Equal(["Total", "TotalProperty"], Assert.Single(_searched).Order());
    }

    [Fact]
    public void TableLeftTheModel_IsSearchedByTableAndEntity()
    {
        Release("1_Initial", [Orders("Id")]);
        Release(Released, []);
        AssertVerdict(ReleaseVerdict.NotUsed, New(Build.DropTable("Orders")));
        Assert.Equal(["Order", "Orders"], Assert.Single(_searched).Order());
    }

    [Theory]
    [InlineData("Total", "b.Property<decimal>(\"Total\"); b.ToTable(\"Orders\");")]
    [InlineData("legacy_id", "b.Property<int>(\"LegacyId\").HasColumnName(\"legacy_id\"); b.ToTable(\"Orders\");")]
    // The default name of an owned type's column.
    [InlineData("Address_Street", "b.OwnsOne(\"Shop.Place\", \"Address\", b1 => { b1.Property<string>(\"Street\"); b1.ToTable(\"Orders\"); });")]
    [InlineData("Cost~", "b.Property<decimal>(\"CostOfDelivery\"); b.ToTable(\"Orders\");")] // EF Core shortened it
    public void OlderModels_AreBuiltOnlyWhenTheirSourceMayMapTheObject(string column, string source)
    {
        // Building one takes some 60 ms, and a project can have hundreds of them.
        Release("1_Initial", [Orders("Id", column)]);
        Release("2_StopUsing", [Orders("Id")]);
        Release("3_Other", [Orders("Id")]);
        Release("4_Last", [Orders("Id")]);
        _sources.Add("1_Initial", source);
        _sources.Add("2_StopUsing", "b.Property<int>(\"Id\"); b.Property<int>(\"Total2\"); b.ToTable(\"Orders\");");
        _sources.Add("3_Other", column == "Cost~" ? source : "b.ToTable(\"Orders\");");

        MigrationOperation drop = New(Build.DropColumn("Orders", column));
        ReleaseUse? use = Compare().GetValueOrDefault(drop);

        Assert.Equal(new ReleaseUse(
            ReleaseVerdict.NotUsed, "Release v1 has not mapped it since 2_StopUsing, and nothing in it mentions the name."), use);
        if (column != "Cost~")
            Assert.Equal(["4_Last", "1_Initial"], _built);
    }

    [Fact]
    public void ReleasedRename_IsFollowedInTheHistory()
    {
        // The column was renamed and left the model, all before the release.
        Release("1_Initial", [Orders("Sum")]);
        Release("2_Rename", [Orders()], Build.RenameColumn("Orders", "Sum", "Total"));
        AssertVerdict(ReleaseVerdict.NotUsed, New(Build.DropColumn("Orders", "Total")));
        Assert.Equal(["Sum", "SumProperty", "Total"], Assert.Single(_searched).Order());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AddedAfterTheRelease(bool withItsTable)
    {
        Release(Released, [Orders("Id")]);
        New(withItsTable ? Build.CreateTable("Orders2", Build.AddColumn("Orders2", "Note")) : Build.AddColumn("Orders2", "Note"));
        AssertUse(
            ReleaseVerdict.NotUsed,
            "Release v1 does not know it: 3_New adds it later, and nothing in the release mentions the name.",
            New(Build.DropColumn("Orders2", "Note")));
    }

    [Fact]
    public void AddedAgainUnderANameOfTheRelease_CountsAsMapped()
    {
        Release(Released, [Orders("Total")]);
        New(Build.DropColumn("Orders", "Total"));
        New(Build.AddColumn("Orders", "Total"));
        AssertVerdict(ReleaseVerdict.StillMapped, New(Build.DropColumn("Orders", "Total")));
    }

    [Fact]
    public void NeverMapped()
    {
        Release("1_Initial", [Orders("Id")]);
        Release(Released, [Orders("Id")]);
        AssertUse(
            ReleaseVerdict.NeverMapped,
            "No model up to release v1 maps it, so the models do not tell whether it is used.",
            New(Build.DropColumn("Orders", "Shadow")));
        Assert.Empty(_searched);
    }

    [Fact]
    public void ModelBeforeTheObjectWasCreatedAgain_DoesNotCount()
    {
        // The mapped column of that name was dropped; the one of today never had a property.
        Release("1_Initial", [Orders("Id", "Note")]);
        Release("2_Drop", [Orders("Id")], Build.DropColumn("Orders", "Note"));
        Release("3_AddByHand", [Orders("Id")], Build.AddColumn("Orders", "Note"));
        AssertVerdict(ReleaseVerdict.NeverMapped, New(Build.DropColumn("Orders", "Note")));
    }

    [Fact]
    public void OlderModelCannotBeRead_IsPassedOver()
    {
        Release("1_Initial", [Orders("Id", "Total")]);
        Release("2_Broken", null);
        Release("3_StopUsingTotal", [Orders("Id")]);
        AssertVerdict(ReleaseVerdict.NotUsed, New(Build.DropColumn("Orders", "Total")));
    }

    // Doubts -----------------------------------------------------------------

    [Fact]
    public void SourcesMentionTheName()
    {
        ReleaseWithoutTotal();
        _mentioned.Add("Total");
        AssertUse(
            ReleaseVerdict.Unconfirmed,
            "The model of release v1 does not map it, but the release still mentions it: src/Report.cs:7.",
            New(Build.DropColumn("Orders", "Total")));
    }

    [Theory]
    [InlineData("CREATE VIEW v AS SELECT \"Total\" FROM \"Orders\"")]
    [InlineData("EXEC RefreshReport @column = 'Total'")]
    public void RawSqlOfTheReleaseMentionsTheName(string sql)
    {
        ReleaseWithoutTotal(Build.Sql(sql));
        AssertUse(
            ReleaseVerdict.Unconfirmed,
            "The model of release v1 does not map it, but the release still mentions it: the raw SQL of 2_StopUsingTotal.",
            New(Build.DropColumn("Orders", "Total")));
    }

    [Fact]
    public void BackfillOfTheRelease_IsNoDoubt()
    {
        ReleaseWithoutTotal(Build.Sql("UPDATE \"Orders\" SET \"Amount\" = \"Total\";"));
        AssertVerdict(ReleaseVerdict.NotUsed, New(Build.DropColumn("Orders", "Total")));
    }

    [Fact]
    public void RawSqlWithTheNameOfTheEntity_IsNoDoubt()
    {
        // SQL knows tables only, and Order is a word of the language.
        Release("1_Initial", [Orders("Id")]);
        Release(Released, [], Build.Sql("CREATE VIEW v AS SELECT 1 FROM x ORDER BY 1"));
        AssertVerdict(ReleaseVerdict.NotUsed, New(Build.DropTable("Orders")));
    }

    [Fact]
    public void FileOrMigrationThatCannotBeRead_IsADoubt()
    {
        ReleaseWithoutTotal();
        _unreadable.Add("1_Initial");
        _unreadFiles.Add("dump.sql");
        AssertUse(
            ReleaseVerdict.Unconfirmed,
            "The model of release v1 does not map it, but not everything could be searched for it: " +
            "dump.sql, the migration 1_Initial.",
            New(Build.DropColumn("Orders", "Total")));
    }

    [Fact]
    public void CustomOperationOfTheRelease_IsADoubt()
    {
        // Nobody but the project knows what it runs.
        ReleaseWithoutTotal(new CreateViewOperation());
        AssertUse(
            ReleaseVerdict.Unconfirmed,
            "The model of release v1 does not map it, but not everything could be searched for it: " +
            "CreateViewOperation in 2_StopUsingTotal.",
            New(Build.DropColumn("Orders", "Total")));
    }

    [Fact]
    public void OneSearchForAllObjects()
    {
        Release("1_Initial", [Orders("A", "B")]);
        Release(Released, [Orders()]);
        _mentioned.Add("B");
        MigrationOperation a = New(Build.DropColumn("Orders", "A"));
        MigrationOperation b = New(Build.DropColumn("Orders", "B"));

        IReadOnlyDictionary<MigrationOperation, ReleaseUse> uses = Compare();

        Assert.Equal(ReleaseVerdict.NotUsed, uses[a].Verdict);
        Assert.Equal(ReleaseVerdict.Unconfirmed, uses[b].Verdict);
        Assert.Equal(1, _searches);
    }

    private readonly Dictionary<string, string> _sources = [];
    private readonly List<string> _built = [];
    private int _searches;

    private sealed class CreateViewOperation : MigrationOperation;

    private static ModelTable Orders(params string[] columns) =>
        new(null, "Orders", ["Order"], [.. columns.Select(column => new ModelColumn(column, [column + "Property"], false))]);

    private void ReleaseWithoutTotal(params MigrationOperation[] operations)
    {
        Release("1_Initial", [Orders("Id", "Total")]);
        Release("2_StopUsingTotal", [Orders("Id")], operations);
    }

    /// <param name="model">Null when it cannot be read.</param>
    private void Release(string id, ModelTable[]? model, params MigrationOperation[] operations)
    {
        if (model is not null)
            _models.Add(id, model);
        _released.Add(Build.Migration(id, operations));
    }

    private MigrationOperation New(MigrationOperation operation)
    {
        _new.Add(Build.Migration($"{_new.Count + 3}_New", [operation]));
        return operation;
    }

    private IReadOnlyDictionary<MigrationOperation, ReleaseUse> Compare() => new ReleaseComparer(
        "release v1",
        _released.Select(migration => migration.Id),
        id =>
        {
            _built.Add(id);
            return _models.TryGetValue(id, out ModelTable[]? model) ? model : throw new InvalidOperationException("no model");
        },
        _sources.GetValueOrDefault,
        id => _unreadable.Contains(id) ? throw new InvalidOperationException("no migration") : _released.Single(m => m.Id == id),
        objects =>
        {
            _searches++;
            _searched.AddRange(objects.Select(names => names.ToArray()));
            return new SourceSearchResult(
                [
                    .. objects.Select(names => names.Intersect(_mentioned).Any()
                        ? new SourceMentions([new SourceLocation("src/Report.cs", 7)], 1)
                        : new SourceMentions([], 0)),
                ],
                _unreadFiles);
        }).Compare(_new, _skipped);

    private void AssertUse(ReleaseVerdict verdict, string explanation, MigrationOperation operation) =>
        Assert.Equal(new ReleaseUse(verdict, explanation), Compare().GetValueOrDefault(operation));

    private void AssertVerdict(ReleaseVerdict verdict, MigrationOperation operation) =>
        Assert.Equal(verdict, Compare().GetValueOrDefault(operation)?.Verdict);
}
