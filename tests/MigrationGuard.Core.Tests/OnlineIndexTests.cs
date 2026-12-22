using Microsoft.EntityFrameworkCore.Migrations.Operations;
using MigrationGuard.Core.Tests.Support;

namespace MigrationGuard.Core.Tests;

/// <summary>
/// An index built online helps only when nothing earlier in its transaction keeps a lock (MC0003, SQL Server). Every
/// shape was measured by the lock lab, cases <c>mc0003-online-*</c>.
/// </summary>
public class OnlineIndexTests
{
    private static readonly CreateIndexRule Rule = new();

    public static TheoryData<string, MigrationOperation[], bool> Before => new()
    {
        { "a lock timeout", [Build.Sql("SET LOCK_TIMEOUT 5000")], false },
        { "rows in another table", [new InsertDataOperation { Table = "Customers" }], false },
        { "a new table", [Build.CreateTable("Notes")], false },
        { "a change of a new table", [Build.CreateTable("Notes"), Build.AddColumn("Notes", "Extra")], false },
        { "a new table with a new name", [Build.CreateTable("Notes_new"), Build.RenameTable("Notes_new", "Notes")], false },
        { "a renamed index of a new table", [Build.CreateTable("Notes"), new RenameIndexOperation { Table = "Notes", Name = "IX_a", NewName = "IX_b" }], false },
        { "a comment on a new table", [Build.CreateTable("Notes"), new AlterTableOperation { Name = "Notes", Comment = "x" }], false },
        { "a renamed index", [new RenameIndexOperation { Table = "Customers", Name = "IX_a", NewName = "IX_b" }], true },
        { "a new table with a key to a new one", [Build.CreateTable("Kinds"), TableWithForeignKey("Notes", "Kinds")], false },
        { "a schema and a sequence", [new EnsureSchemaOperation { Name = "app" }, new CreateSequenceOperation { Name = "numbers" }], false },
        { "a statement outside of the transaction", [Build.AddColumn("Orders", "Extra"), Build.Sql("SET LOCK_TIMEOUT 5000", suppressTransaction: true)], false },
        { "a column", [Build.AddColumn("Orders", "Extra")], true },
        { "a column of another table", [Build.AddColumn("Customers", "Extra")], true },
        { "a new table with a key to an old one", [TableWithForeignKey("Notes", "Orders")], true },
        { "another online index", [Online("Orders", "IX_a")], true },
        { "an update", [Build.UpdateData("Orders")], true },
        { "raw SQL", [Build.Sql("UPDATE Orders SET Note = ''")], true },
        { "a renamed old table", [Build.RenameTable("Customers", "Clients")], true },
    };

    [Theory]
    [MemberData(nameof(Before))]
    public void Analyze_OnlineIndexAfter(string _, MigrationOperation[] before, bool reported)
    {
        CreateIndexOperation index = Online("Orders", "IX_Orders_Note");
        MigrationInfo migration = Build.Migration("001_Index", [.. before, index]);

        Diagnostic[] found = [.. Rule.Analyze(migration, Build.SqlServer())];

        Assert.Equal(reported ? [Severity.Warning] : [], found.Select(d => d.Severity));
        Assert.All(found, d => Assert.Contains("\"IX_Orders_Note\"", d.Message));
        Assert.All(found, d => Assert.Contains("until the transaction ends", d.Message));
    }

    [Fact]
    public void Analyze_OperationAfterTheOnlineIndex_IsSilent()
    {
        // Measured: the build lets others in, and the change of metadata after it is short.
        MigrationInfo migration = Build.Migration("002_Index", [Online("Orders", "IX_a"), Build.AddColumn("Orders", "Extra")]);

        Assert.Empty(Rule.Analyze(migration, Build.SqlServer()));
    }

    [Fact]
    public void Analyze_OnlineIndexOnANewTable_IsSilent()
    {
        MigrationInfo migration = Build.Migration("003_Index",
            [Build.AddColumn("Orders", "Extra"), Build.CreateTable("Notes"), Online("Notes", "IX_a")]);

        Assert.Empty(Rule.Analyze(migration, Build.SqlServer()));
    }

    public static TheoryData<MigrationOperation, string> Messages => new()
    {
        { Build.AddColumn("Customers", "Extra"), "locks a table until the transaction ends, so others wait for the whole build: AddColumn on \"Customers\"." },
        { new RenameIndexOperation { Table = "Customers", Name = "IX_a", NewName = "IX_b" }, "RenameIndex on \"Customers\"." },
        { TableWithForeignKey("Notes", "Customers"), "CreateTable on \"Notes\", with a foreign key to an existing table." },
        { Build.UpdateData("Orders"), "may lock a table until the transaction ends" },
        { Build.Sql("UPDATE Orders SET Note = ''"), "may lock a table until the transaction ends, so others wait for the whole build: raw SQL." },
    };

    [Theory]
    [MemberData(nameof(Messages))]
    public void Analyze_MessageNamesTheEarlierOperation(MigrationOperation earlier, string expected)
    {
        MigrationInfo migration = Build.Migration("004_Index", [earlier, Online("Orders", "IX_a")]);

        Assert.Contains(expected, Assert.Single(Rule.Analyze(migration, Build.SqlServer())).Message);
    }

    [Theory]
    [InlineData(9, true)]
    [InlineData(10, false)]
    public void Analyze_LockOfAnEarlierMigration_CountsOnlyInASharedTransaction(int efCoreMajor, bool reported)
    {
        MigrationInfo[] pending =
        [
            Build.MigrationOnEfCore(efCoreMajor, "005_Column", Build.AddColumn("Orders", "Extra")),
            Build.MigrationOnEfCore(efCoreMajor, "006_Index", Online("Orders", "IX_a")),
        ];

        IReadOnlyList<Diagnostic> found = new MigrationAnalyzer([Rule])
            .Analyze(pending, Build.SqlServer(), new AnalysisOptions { DeployedTogether = true }).Diagnostics;

        Assert.Equal(reported ? ["006_Index"] : [], found.Select(d => d.MigrationId));
        Assert.All(found, d => Assert.Contains("\"005_Column\"", d.Message));
    }

    [Fact]
    public void Analyze_ConcurrentIndexOnPostgreSql_HasATransactionOfItsOwn()
    {
        MigrationInfo migration = Build.Migration("007_Index",
            [Build.AddColumn("Orders", "Extra"), Build.Annotated(Build.CreateIndex("Orders", "IX_a"), "Npgsql:CreatedConcurrently", true)]);

        Assert.Empty(Rule.Analyze(migration, Build.PostgreSql()));
    }

    private static CreateIndexOperation Online(string table, string name) =>
        Build.Annotated(Build.CreateIndex(table, name), "SqlServer:Online", true);

    private static CreateTableOperation TableWithForeignKey(string name, string principalTable)
    {
        CreateTableOperation table = Build.CreateTable(name);
        table.ForeignKeys.Add(Build.AddForeignKey(name, $"FK_{name}", principalTable));
        return table;
    }
}
