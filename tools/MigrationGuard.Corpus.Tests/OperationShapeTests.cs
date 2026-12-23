using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using MigrationGuard.Core;

namespace MigrationGuard.Corpus.Tests;

/// <summary>One verdict covers all findings of one shape, so whatever decides the verdict has to be in it.</summary>
public partial class OperationShapeTests
{
    [Theory]
    [InlineData("now()", "now()")]
    [InlineData("(NOW ( ))", "other-")] // only the usual spelling is known; anything else is still told apart
    [InlineData("((getutcdate()))", "getutcdate()")]
    [InlineData("now() AT TIME ZONE 'utc'", "now() at time zone utc")]
    [InlineData("gen_random_uuid()", "gen_random_uuid()")]
    [InlineData("newid()", "newid()")]
    [InlineData("((0))", "literal")]
    [InlineData("N'secret'", "literal")]
    [InlineData("'{}'::jsonb", "literal as jsonb")]
    [InlineData("'x'::secret_domain", "literal as other-")]
    [InlineData("nextval('secret_seq'::regclass)", "next value of a sequence")]
    [InlineData("NEXT VALUE FOR [secret].[Seq]", "next value of a sequence")]
    [InlineData("secret_function()", "other-")]
    [InlineData("(now()) + (interval '1 day')", "other-")]
    public void ADefault_HasAClass_AndNeverTheTextOfTheProject(string sql, string expected)
    {
        string shape = Shape("MC0011", builder => builder.AddColumn<string>("Name", "Orders", "text", nullable: false, defaultValueSql: sql));

        Assert.StartsWith($"AddColumnOperation; default={expected}", shape);
        Assert.EndsWith("; table=existing; type=text", shape);
        Assert.DoesNotContain("secret", shape, StringComparison.OrdinalIgnoreCase);
        Assert.Matches(OperationShape.Form(), shape);
    }

    [Fact]
    public void AConstantDefault_IsNotSql() =>
        Assert.Equal(
            "AddColumnOperation; default=constant; table=existing; type=integer by default",
            Shape("MC0011", builder => builder.AddColumn<int>("Count", "Orders", nullable: false, defaultValue: 5)));

    [Theory]
    [InlineData("character varying(50)", "character varying(50)")]
    [InlineData("varchar (50)", "varchar(50)")]
    [InlineData("numeric(10, 2)", "numeric(10, 2)")]
    [InlineData("timestamp(3) with time zone", "timestamp(3) with time zone")]
    [InlineData("integer[]", "integer[]")]
    [InlineData("nvarchar(max)", "nvarchar(max)")]
    [InlineData("varchar(50) CHARACTER SET utf8mb4 COLLATE secret_ci", "varchar(50) with character set")]
    [InlineData("secret_enum", "other-")]
    [InlineData("enum('secret')", "other-")]
    public void ATypeOfTheDatabase_IsNamed_AndOneOfTheProjectIsNot(string type, string expected)
    {
        string shape = Shape("MC0005", builder => builder.AlterColumn<string>("Name", "Orders", type, oldClrType: typeof(string), oldType: "text"));

        Assert.StartsWith("AlterColumnOperation; from=text; table=existing; to=" + expected, shape);
        Assert.DoesNotContain("secret", shape);
        Assert.Matches(OperationShape.Form(), shape);
    }

    [Fact]
    public void ATypeTheMigrationDoesNotName_IsTheDefaultOne_OrSaysThatNobodyKnows()
    {
        Assert.Equal(
            "AlterColumnOperation; from=integer by default; table=existing; to=not named, datetime",
            WithoutColumn().Replace(Shape("MC0005", builder => builder.AlterColumn<DateTime>("Name", "Orders", oldClrType: typeof(int))), ""));
        Assert.EndsWith(
            "to=not named, datetime",
            Shape("MC0005", builder => builder.AlterColumn<DateTime?>("Name", "Orders", oldClrType: typeof(int))));
        Assert.EndsWith(
            "to=not named, other",
            Shape("MC0005", builder => builder.AlterColumn<Lazy<int>>("Name", "Orders", oldClrType: typeof(int))));
        Assert.EndsWith(
            "to=not named, other",
            Shape("MC0005", builder => builder.AlterColumn<DayOfWeekOfTheProject>("Name", "Orders", oldClrType: typeof(int))));
    }

    private enum DayOfWeekOfTheProject;

    /// <summary>Only the model of the project knows the new type then, so every column has to be looked up.</summary>
    [Fact]
    public void ColumnsWhoseNewTypeIsNotNamed_AreToldApart()
    {
        static string Of(string column, string? type) => Shape("MC0005", builder =>
            builder.AlterColumn<string>(column, "Orders", type, oldClrType: typeof(string), oldType: "nvarchar(max)"),
            DbProvider.SqlServer(2022));

        Assert.Matches("^AlterColumnOperation; column=other-[0-9a-f]{12}; from=nvarchar\\(max\\); table=existing; to=not named, string$", Of("Secret", null));
        Assert.NotEqual(Of("Secret", null), Of("Other", null));
        Assert.Equal(Of("Secret", "nvarchar(50)"), Of("Other", "nvarchar(50)"));
    }

    [Fact]
    public void TwoUnknownTexts_AreToldApart()
    {
        string First(string sql) => Shape("MC0011", b => b.AddColumn<int>("A", "Orders", "int", nullable: false, defaultValueSql: sql));

        Assert.NotEqual(First("one()"), First("two()"));
        Assert.Equal(First("one()"), First(" ( ONE() )"));
    }

    [Fact]
    public void ATableOfTheSameMigration_IsNew()
    {
        Assert.Equal("CreateIndexOperation; build=plain; table=new; transaction=shared", Shape("MC0003", builder =>
        {
            builder.CreateTable("Orders", table => new { Id = table.Column<int>() });
            builder.CreateIndex("IX", "Orders", "Id");
        }));
        Assert.Equal("CreateIndexOperation; build=plain; table=new; transaction=shared", Shape("MC0003", builder =>
        {
            builder.CreateTable("Draft", table => new { Id = table.Column<int>() });
            builder.RenameTable("Draft", newName: "Orders");
            builder.CreateIndex("IX", "Orders", "Id");
        }));
    }

    /// <summary>The running application uses the name of the old table.</summary>
    [Fact]
    public void ATableThatTakesTheNameOfAnOlderOne_IsNotNew() =>
        Assert.Contains("table=replaced", Shape("MC0003", builder =>
        {
            builder.DropTable("Orders");
            builder.CreateTable("Orders", table => new { Id = table.Column<int>() });
            builder.CreateIndex("IX", "Orders", "Id");
        }));

    [Fact]
    public void AnIndex_SaysHowItIsBuilt_AndWhetherItIsAloneInItsTransaction()
    {
        Assert.Equal("CreateIndexOperation; build=plain; table=existing; transaction=alone",
            Shape("MC0003", builder => builder.CreateIndex("IX", "Orders", "Id")));
        Assert.Equal("CreateIndexOperation; before=addcolumn; build=non-blocking; table=existing; transaction=shared",
            OnlineIndexAfter(builder => builder.AddColumn<int>("Count", "Orders", nullable: true)));
    }

    /// <summary>An online build blocks others only through a lock that an earlier operation keeps.</summary>
    [Fact]
    public void AnOnlineIndex_NamesTheFirstEarlierOperationOnAnExistingTable()
    {
        Assert.Contains("; before=nothing;", OnlineIndexAfter(_ => { }));
        Assert.Contains("; before=nothing;", OnlineIndexAfter(builder =>
        {
            builder.CreateTable("Notes", table => new { Id = table.Column<int>() });
            builder.AddColumn<int>("Count", "Notes", nullable: true);
            builder.InsertData("Orders", "Id", 1);
        }));
        Assert.Contains("; before=dropcolumn;", OnlineIndexAfter(builder =>
        {
            builder.CreateTable("Notes", table => new { Id = table.Column<int>() });
            builder.DropColumn("A", "Customers");
            builder.AddColumn<int>("Count", "Orders", nullable: true);
        }));
        Assert.Contains("; before=createtable;", OnlineIndexAfter(builder => builder.CreateTable(
            "Notes",
            table => new { OrderId = table.Column<int>() },
            constraints: table => table.ForeignKey("FK", note => note.OrderId, "Orders", "Id"))));
        Assert.Contains("; before=altertable;", OnlineIndexAfter(builder => builder.AlterTable("Orders", comment: "c")));
        Assert.DoesNotContain("before=", Shape("MC0003", builder =>
        {
            builder.DropColumn("A", "Orders");
            builder.CreateIndex("IX", "Orders", "Id");
        }, DbProvider.SqlServer(2022)));
    }

    [Fact]
    public void ADroppedIndex_DoesNotDependOnEarlierOperations() =>
        Assert.Equal("DropIndexOperation; build=non-blocking; table=existing; transaction=shared", Shape("MC0018", builder =>
        {
            builder.DropColumn("A", "Orders");
            builder.DropIndex("IX", "Orders").Annotation("Npgsql:CreatedConcurrently", true);
        }));

    /// <summary>Whether raw SQL locks a table is in its text only.</summary>
    [Fact]
    public void AnOnlineIndex_AfterRawSql_DependsOnTheText()
    {
        static string After(params string[] statements) => OnlineIndexAfter(builder =>
        {
            foreach (string sql in statements)
                builder.Sql(sql);
        });

        Assert.Contains("; before=other-", After("UPDATE secret SET a = 1"));
        Assert.NotEqual(After("UPDATE secret SET a = 1"), After("SELECT 1"));
        Assert.NotEqual(After("SELECT 1"), After("SELECT 1", "UPDATE secret SET a = 1"));
        Assert.Contains("; before=other-", OnlineIndexAfter(builder =>
        {
            builder.Sql("SELECT 1");
            builder.DropColumn("A", "Orders");
        }));
    }

    [Fact]
    public void AnOnlineIndex_DoesNotDependOnAnotherTransaction() =>
        Assert.Equal("CreateIndexOperation; before=nothing; build=non-blocking; table=existing; transaction=alone",
            OnlineIndexAfter(builder =>
            {
                builder.DropColumn("A", "Orders");
                builder.Sql("SELECT 1", suppressTransaction: true);
            }));

    private static string OnlineIndexAfter(Action<MigrationBuilder> earlier) => Shape("MC0003", builder =>
    {
        earlier(builder);
        builder.CreateIndex("IX", "Orders", "Count").Annotation("SqlServer:Online", true);
    }, DbProvider.SqlServer(2022));

    [Fact]
    public void AForeignKey_NamesTheStateOfBothTables()
    {
        Assert.Equal("AddForeignKeyOperation; column=new; principal=existing; table=existing", Shape("MC0006", builder =>
        {
            builder.AddColumn<int>("CustomerId", "Orders", nullable: true);
            builder.AddForeignKey("FK", "Orders", "CustomerId", "Customers", principalColumn: "Id");
        }));
        Assert.Equal("AddForeignKeyOperation; column=existing; principal=new; table=existing", Shape("MC0006", builder =>
        {
            builder.CreateTable("Customers", table => new { Id = table.Column<int>() });
            builder.AddForeignKey("FK", "Orders", "CustomerId", "Customers", principalColumn: "Id");
        }));
    }

    [Fact]
    public void ADroppedColumn_ThatTheMigrationAdded_IsNew()
    {
        Assert.Equal("DropColumnOperation; column=existing; table=existing", Shape("MC0001", builder => builder.DropColumn("A", "Orders")));
        Assert.Equal("DropColumnOperation; column=new; table=existing", Shape("MC0001", builder =>
        {
            builder.AddColumn<int>("A", "Orders", nullable: true);
            builder.DropColumn("A", "Orders");
        }));
    }

    [Theory]
    [InlineData(null, "sales", "schema")]
    [InlineData("Invoices", null, "name")]
    [InlineData("Invoices", "sales", "name and schema")]
    public void ARenamedTable_SaysWhatChanges(string? name, string? schema, string expected) =>
        Assert.Equal($"RenameTableOperation; change={expected}; table=existing",
            Shape("MC0002", builder => builder.RenameTable("Orders", newName: name, newSchema: schema)));

    /// <summary>Raw SQL is not read, so only one that can be about a new table gets a verdict of its own.</summary>
    [Fact]
    public void RawSqlThatChangesData_IsOneShape_UnlessItNamesANewTable()
    {
        Assert.Equal("SqlOperation; schema-change=no; sql=existing tables",
            Shape("MC0007", builder => builder.Sql("UPDATE secret SET a = 1")));
        string named = Shape("MC0007", builder =>
        {
            builder.CreateTable("Orders", table => new { Id = table.Column<int>() });
            builder.Sql("UPDATE \"orders\" SET a = 1");
        });
        Assert.StartsWith("SqlOperation; schema-change=new tables; sql=other-", named);
    }

    /// <summary>The lock of a schema change is held during a data change only when the schema change comes first.</summary>
    [Fact]
    public void ADataChange_SaysWhenTheSchemaOfAnExistingTableChanges()
    {
        static void Data(MigrationBuilder builder) => builder.Sql("UPDATE a SET b = 1");
        static void Schema(MigrationBuilder builder) => builder.DropColumn("A", "Orders");
        static string Of(int operation, params Action<MigrationBuilder>[] steps) =>
            Shape("MC0007", builder => Array.ForEach(steps, step => step(builder)), operation: operation);

        Assert.Equal("SqlOperation; schema-change=before; sql=existing tables", Of(1, Schema, Data));
        Assert.Equal("SqlOperation; schema-change=after; sql=existing tables", Of(0, Data, Schema));
        Assert.Equal("SqlOperation; schema-change=between data changes; sql=existing tables",
            Of(0, Data, Schema, builder => builder.DeleteData("Orders", "Id", 1)));
        Assert.StartsWith("SqlOperation; schema-change=other-", Of(0, Data, Schema, builder => builder.Sql("CREATE VIEW v AS SELECT 1")));
        Assert.NotEqual(Of(0, Data, Schema, Data), Of(0, Data, Schema, builder => builder.Sql("CREATE VIEW v AS SELECT 1")));
        Assert.Equal("SqlOperation; schema-change=after; sql=existing tables", Of(0, Data, Data, Schema));
        Assert.StartsWith("SqlOperation; schema-change=other-",
            Of(1, builder => builder.Sql("ALTER TABLE a ADD c int"), Data, Schema));
    }

    [Fact]
    public void ALockTimeout_DependsOnWhatTheWholeMigrationChanges()
    {
        Assert.Equal("CreateTableOperation; schema-change=no; table=new", Shape("MC0008", builder =>
            builder.CreateTable("Orders", table => new { Id = table.Column<int>() })));
        Assert.Equal("CreateTableOperation; schema-change=existing tables; table=new", Shape("MC0008", builder =>
        {
            builder.CreateTable("Orders", table => new { Id = table.Column<int>() });
            builder.DropColumn("A", "Customers");
        }, operation: 0));
    }

    /// <summary>A foreign key locks its parent, also when CREATE TABLE makes it.</summary>
    [Fact]
    public void ALockTimeout_OfANewTable_SaysWhatElseIsTouched()
    {
        static string Of(Action<MigrationBuilder>? more = null, bool parentIsNew = false) => Shape("MC0008", builder =>
        {
            builder.CreateTable("Customers2", table => new { Id = table.Column<int>() });
            if (parentIsNew || more is null)
            {
                builder.CreateTable("Orders", table => new { Id = table.Column<int>() },
                    constraints: table => table.ForeignKey("FK", row => row.Id, parentIsNew ? "Customers2" : "Customers", "Id"));
            }

            more?.Invoke(builder);
        }, operation: 0);

        Assert.Equal("CreateTableOperation; schema-change=parent of a new table; table=new", Of());
        Assert.Equal("CreateTableOperation; schema-change=no; table=new", Of(_ => { }, parentIsNew: true));
        Assert.Equal("CreateTableOperation; schema-change=parent of a new table; table=new",
            Of(builder => builder.AddForeignKey("FK2", "Customers2", "Id", "Customers", principalColumn: "Id")));
        Assert.Equal("CreateTableOperation; data=changed; schema-change=no; table=new",
            Of(builder => builder.DeleteData("Customers", "Id", 1)));
        Assert.Equal("CreateTableOperation; data=inserted; schema-change=no; table=new",
            Of(builder => builder.InsertData("Customers", "Id", 1)));
        Assert.Equal("CreateTableOperation; schema-change=no; table=new",
            Of(builder => builder.InsertData("Customers2", "Id", 1)));
        Assert.StartsWith("CreateTableOperation; data=other-", Of(builder => builder.Sql("UPDATE secret SET a = 1")));
    }

    [Fact]
    public void ANewTableWithAForeignKeyToItself_TouchesNoExistingTable() =>
        Assert.Equal("CreateTableOperation; schema-change=no; table=new", Shape("MC0008", builder =>
            builder.CreateTable("Orders", table => new { Id = table.Column<int>(), Parent = table.Column<int>() }, schema: "sales",
                constraints: table => table.ForeignKey("FK", row => row.Parent, "Orders", "Id", principalSchema: "sales"))));

    /// <summary>EF Core does not say that these operations have a table.</summary>
    [Fact]
    public void ADroppedIndex_IsASchemaChangeOfItsTable()
    {
        Assert.Equal("DropIndexOperation; schema-change=existing tables; table=existing",
            Shape("MC0008", builder => builder.DropIndex("IX", "Orders")));
        Assert.Equal("DropIndexOperation; build=plain; table=not named; transaction=alone",
            Shape("MC0018", builder => builder.DropIndex("IX")));
    }

    /// <summary>A backfill with the value that the column already has loses nothing, and neither does one of a row that Down
    /// keeps. Only the values and the keys show that.</summary>
    [Fact]
    public void Backfills_WithOtherValuesOrRows_AreToldApart()
    {
        static string Of(int value = 2, int deleted = 1, bool renames = false) => Shape("MC0009",
            up =>
            {
                if (renames)
                    up.RenameColumn("Old", "Orders", "A");
                up.UpdateData("Orders", "Id", 1, "A", value);
            },
            down: down => down.DeleteData("Orders", "Id", deleted));
        string raw = Shape("MC0009",
            up => up.Sql("UPDATE secret SET a = 1"), down: down => down.DropColumn("A", "Orders"));

        Assert.Matches("^UpdateDataOperation; down=other-[0-9a-f]{12}; table=existing$", Of());
        Assert.Equal(Of(), Of());
        Assert.NotEqual(Of(), Of(value: 0));
        Assert.NotEqual(Of(), Of(deleted: 5));
        Assert.NotEqual(Of(renames: true), Of(value: 0, renames: true));
        Assert.StartsWith("SqlOperation; down=other-", raw);
    }

    [Fact]
    public void AFindingWithoutAnOperation_HasAShapeToo()
    {
        var migration = new MigrationInfo("20260101000000_First", [], []);

        Assert.StartsWith("unknown; message=", OperationShape.Of(
            Finding("MC0001", "Drops a column."), migration, operation: null, new AnalysisContext(DbProvider.PostgreSql(16))));
    }

    /// <summary>A verdict is about a text. When a rule says something else, somebody has to read it again.</summary>
    [Fact]
    public void TheTextOfTheRule_IsPartOfTheShape_WithoutTheNamesAndNumbersInIt()
    {
        static string With(string message, string? advice = "Expand first.") =>
            Shape("MC0001", builder => builder.DropColumn("A", "Orders"), message: message, advice: advice);

        string first = With("Drops column \"A\" (3 operation(s)) from \"Orders\".");

        Assert.Matches("^DropColumnOperation; column=existing; message=[0-9a-f]{8}; table=existing$", first);
        Assert.Equal(first, With("Drops column \"B\" (12 operation(s)) from \"Customers\"."));
        Assert.NotEqual(first, With("Removes column \"A\" (3 operation(s)) from \"Orders\"."));
        Assert.NotEqual(first, With("Drops column \"A\" (3 operation(s)) from \"Orders\".", advice: null));
    }

    [Fact]
    public void ADataChangeOutsideOfTheTransaction_IsAnotherShape() =>
        Assert.Equal("SqlOperation; schema-change=no; sql=existing tables; transaction=none",
            Shape("MC0007", builder => builder.Sql("UPDATE a SET b = 1", suppressTransaction: true)));

    /// <summary>The advice for PostgreSQL is a CHECK constraint first; a migration can already do that.</summary>
    [Fact]
    public void ANotNullColumn_WithACheckBefore_IsAShapeOfItsOwn()
    {
        static void Alter(MigrationBuilder builder) =>
            builder.AlterColumn<int>("A", "Orders", nullable: false, oldClrType: typeof(int), oldNullable: true);

        Assert.Equal("AlterColumnOperation; check=no; table=existing; type=same", Shape("MC0004", builder =>
        {
            builder.Sql("UPDATE a SET b = 1");
            Alter(builder);
        }));
        Assert.StartsWith("AlterColumnOperation; check=other-", Shape("MC0004", builder =>
        {
            builder.Sql("ALTER TABLE a ADD CONSTRAINT c CHECK (b IS NOT NULL) NOT VALID");
            Alter(builder);
        }));
        Assert.StartsWith("AlterColumnOperation; check=other-", Shape("MC0004", builder =>
        {
            builder.AddCheckConstraint("c", "Orders", "\"A\" is not null");
            Alter(builder);
        }));
    }

    /// <summary>One statement does both, and a new type can need far more work than NOT NULL.</summary>
    [Theory]
    [InlineData("varchar(50)", "varchar(50)", "same")]
    [InlineData("longtext", "varchar(50)", "changed")]
    [InlineData("varchar(50) CHARACTER SET latin1", "varchar(50) CHARACTER SET utf8mb4", "changed")]
    [InlineData("int", null, "same")]
    public void ANotNullColumn_SaysWhetherItsTypeChangesToo(string before, string? after, string expected) =>
        Assert.Equal($"AlterColumnOperation; check=no; table=existing; type={expected}",
            Shape("MC0004", builder => builder.AlterColumn<int>("A", "Orders", after, nullable: false,
                oldClrType: typeof(int), oldType: before, oldNullable: true), DbProvider.MySql(8)));

    [Fact]
    public void TwoBackfills_WhereNamesProveNothing_AreToldApart()
    {
        static string Of(string table, string dropped) => Shape("MC0009",
            up =>
            {
                up.RenameColumn("Old", table, "New");
                up.UpdateData(table, "Id", 1, "New", 2);
            },
            down: down => down.DropColumn(dropped, table));

        Assert.NotEqual(Of("Orders", "New"), Of("Orders", "Other"));
        Assert.Equal(Of("Orders", "New"), Of("Orders", "New"));
    }

    private static Diagnostic Finding(string rule, string message, string? advice = null) =>
        new(rule, Severity.Error, "20260101000000_First", message, advice, "https://example.com");

    [GeneratedRegex("; column=other-[0-9a-f]{12}")]
    private static partial Regex WithoutColumn();

    [GeneratedRegex("; message=[0-9a-f]{8}")]
    private static partial Regex WithoutMessage();

    /// <summary>The shape of the last operation, or of the given one. Without a message it is left out.</summary>
    private static string Shape(
        string rule, Action<MigrationBuilder> up, ProviderProfile? provider = null, int? operation = null, Action<MigrationBuilder>? down = null,
        string message = "", string? advice = null)
    {
        provider ??= DbProvider.PostgreSql(16);
        List<MigrationOperation> operations = Build(up);
        var migration = new MigrationInfo("20260101000000_First", operations, down is null ? [] : Build(down));
        string shape = OperationShape.Of(Finding(rule, message, advice), migration, operation ?? operations.Count - 1, new AnalysisContext(provider));
        return message.Length > 0 ? shape : WithoutMessage().Replace(shape, "");

        List<MigrationOperation> Build(Action<MigrationBuilder> build)
        {
            var builder = new MigrationBuilder(provider.ActiveProvider);
            build(builder);
            return builder.Operations;
        }
    }
}
