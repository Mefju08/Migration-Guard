using Microsoft.EntityFrameworkCore.Migrations.Operations;
using MigrationGuard.Core.Tests.Support;

namespace MigrationGuard.Core.Tests;

/// <summary>Nobody uses a table the migration itself created, so no rule about locks reports it.</summary>
public class NewTableTests
{
    private static readonly AnalysisContext Context = Build.PostgreSql(16, "Notes", "Orders");

    private static readonly Dictionary<string, (IMigrationRule Rule, Func<string, MigrationOperation> Operation)> Rules = new()
    {
        [RuleIds.MC0003] = (new CreateIndexRule(), t => Build.CreateIndex(t, "IX_a")),
        [RuleIds.MC0004] = (new SetNotNullRule(), t => Build.SetNotNull(t, "Body")),
        [RuleIds.MC0005] = (new AlterColumnTypeRule(), t => Build.AlterColumnType(t, "Id", typeof(int), typeof(long), "integer", "bigint")),
        [RuleIds.MC0011] = (new AddNotNullColumnRule(), t => Build.AddNotNullColumnWithDefault(t, "At", sqlDefault: "clock_timestamp()")),
        [RuleIds.MC0012] = (new AddCheckConstraintRule(), t => Build.AddCheckConstraint(t, "CK_a")),
        [RuleIds.MC0013] = (new AddGeneratedColumnRule(), t => Build.GeneratedColumn(t, "Total", stored: true)),
        [RuleIds.MC0014] = (new AddIdentityColumnRule(), t => Build.IdentityColumn(t, "Number")),
        [RuleIds.MC0015] = (new AddUniqueConstraintRule(), t => Build.AddUniqueConstraint(t, "AK_a")),
        [RuleIds.MC0018] = (new DropIndexRule(), t => Build.DropIndex(t, "IX_a")),
    };

    public static TheoryData<string> RuleIdsOfLockRules => new(Rules.Keys);

    [Theory]
    [MemberData(nameof(RuleIdsOfLockRules))]
    public void Analyze_TableFromTheSameMigration_IsSilent(string ruleId) =>
        Assert.Empty(Report(ruleId, op => [Build.CreateTable("Notes"), op("Notes")]));

    [Theory]
    [MemberData(nameof(RuleIdsOfLockRules))]
    public void Analyze_AnotherTable_IsReported(string ruleId) =>
        Assert.Single(Report(ruleId, op => [Build.CreateTable("Notes"), op("Orders")]));

    [Fact]
    public void Analyze_SameNameInAnotherSchema_IsReported()
    {
        CreateTableOperation created = Build.CreateTable("Orders");
        created.Schema = "archive";

        Assert.Single(Report(RuleIds.MC0003, op => [created, op("Orders")]));
    }

    [Fact]
    public void Analyze_RenamedNewTable_IsSilent() =>
        Assert.Empty(Report(RuleIds.MC0004, op => [Build.CreateTable("Notes_new"), Build.RenameTable("Notes_new", "Notes"), op("Notes")]));

    [Fact]
    public void Analyze_OldTableThatTakesTheNameOfANewOne_IsReported() =>
        Assert.Single(Report(RuleIds.MC0004, op =>
            [Build.CreateTable("Notes"), Build.RenameTable("Notes", "Other"), Build.RenameTable("Orders", "Notes"), op("Notes")]));

    [Fact]
    public void Analyze_OperationBeforeTheTableIsReplaced_IsReported() =>
        Assert.Single(Report(RuleIds.MC0003, op => [op("Orders"), Build.DropTable("Orders"), Build.CreateTable("Orders")]));

    [Fact]
    public void Analyze_RebuiltTableThatTakesTheOldName_IsReported()
    {
        // The running application uses that name, and its queries wait for whatever is done to the full copy.
        Assert.Single(Report(RuleIds.MC0003, op =>
            [Build.CreateTable("Orders_new"), Build.DropTable("Orders"), Build.RenameTable("Orders_new", "Orders"), op("Orders")]));
        Assert.Single(Report(RuleIds.MC0003, op =>
        [
            Build.CreateTable("Orders_new"), Build.RenameTable("Orders", "Orders_old"),
            Build.RenameTable("Orders_new", "Orders"), op("Orders"),
        ]));
    }

    [Theory]
    [InlineData("Notes", "Kinds", 0)]
    [InlineData("Notes", "Customers", 0)] // no rows to check, and the short lock on the parent has no lighter way (MC0008)
    [InlineData("Orders", "Kinds", 1)]
    [InlineData("Orders", "Customers", 1)]
    public void Analyze_ForeignKey_IsReportedWhenTheTableWithItHasRows(string table, string principalTable, int expected)
    {
        MigrationInfo migration = Build.Migration("001_Fk",
            [Build.CreateTable("Notes"), Build.CreateTable("Kinds"), Build.AddForeignKey(table, "FK_a", principalTable)]);

        Assert.Equal(expected, new AddForeignKeyRule().Analyze(migration, Context).Count());
    }

    [Theory]
    [InlineData("INSERT INTO \"Notes\" SELECT * FROM \"Orders\"", Severity.Warning)] // these rows are checked, too
    [InlineData("INSERT INTO \"Notebooks\" SELECT * FROM \"Orders\"", null)]
    public void Analyze_ForeignKeyOfANewTableThatSqlFills_IsReported(string sql, Severity? expected)
    {
        MigrationInfo migration = Build.Migration("002_Fk",
            [Build.CreateTable("Notes"), Build.Sql(sql), Build.AddForeignKey("Notes", "FK_a", "Customers")]);

        Assert.Equal(expected, new AddForeignKeyRule().Analyze(migration, Context).SingleOrDefault()?.Severity);
    }

    [Fact]
    public void Analyze_ForeignKeyOfANewTableThatSqlFilledUnderItsFirstName_IsReported()
    {
        MigrationInfo migration = Build.Migration("001_New",
            [Build.CreateTable("NewNotes"), Build.Sql("INSERT INTO \"NewNotes\" SELECT * FROM \"Old\""), Build.RenameTable("NewNotes", "Notes"),
                Build.AddForeignKey("Notes", "FK_a", "Customers")]);

        Assert.Equal(Severity.Warning, Assert.Single(new AddForeignKeyRule().Analyze(migration, Context)).Severity);
    }

    [Fact]
    public void Analyze_DropIndexWithoutATableName_IsReported()
    {
        MigrationInfo migration = Build.Migration("001_Drop",
            [Build.CreateTable("Notes"), new DropIndexOperation { Name = "IX_a" }]);

        Assert.Single(new DropIndexRule().Analyze(migration, Context));
    }

    private static IEnumerable<Diagnostic> Report(string ruleId, Func<Func<string, MigrationOperation>, MigrationOperation[]> up)
    {
        (IMigrationRule rule, Func<string, MigrationOperation> operation) = Rules[ruleId];
        return rule.Analyze(Build.Migration("001_New", up(operation)), Context);
    }
}
