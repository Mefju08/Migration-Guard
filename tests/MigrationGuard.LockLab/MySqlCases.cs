using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.EntityFrameworkCore.Migrations.Operations.Builders;
using static MigrationGuard.LockLab.LabCase;

namespace MigrationGuard.LockLab;

/// <summary>What the lab measures on MySQL, with the same tables as <see cref="PostgreSqlCases"/>.</summary>
public static class MySqlCases
{
    public static IReadOnlyList<LabCase> All { get; } =
    [
        // MC0001, MC0002
        Operation("mc0001-drop-column", "Drop a column", b => b.DropColumn("note", "orders"))
            with { PreviousVersionQuery = "SELECT note FROM orders LIMIT 1" },
        Operation("mc0001-drop-table", "Drop a table", b => b.DropTable("orders"))
            with { PreviousVersionQuery = "SELECT id FROM orders LIMIT 1" },
        Organizational("mc0001-advice", "Two releases", "stop using the"),
        // Oracle's provider reads the type of the column from the model.
        new LabCase("mc0002-rename-column", "Rename a column", CaseRole.Operation,
            new LabMigration(b => b.RenameColumn("note", "orders", "remark"), TargetModel: m => m.Entity("Row", row =>
            {
                row.ToTable("orders").HasNoKey();
                row.Property<string>("Remark").HasColumnName("remark").HasColumnType("varchar(100)");
            })))
        {
            PreviousVersionQuery = "SELECT note FROM orders LIMIT 1",
        },
        Operation("mc0002-rename-table", "Rename a table", b => b.RenameTable("orders", newName: "purchases"))
            with { PreviousVersionQuery = "SELECT id FROM orders LIMIT 1" },
        Organizational("mc0002-advice", "Two releases", "dual-write"),

        // MC0003
        Operation("mc0003-create-index", "Create an index", b => b.CreateIndex("ix_orders_note", "orders", "note")),
        Operation("mc0003-new-table", "Create an index on a table from the same migration", b =>
        {
            CreateOrderNotes(b);
            b.CreateIndex("ix_order_notes_order_id", "order_notes", "order_id");
        }),

        // MC0004
        Operation("mc0004-set-not-null", "Make a column NOT NULL", b => SetNotNull(b, "orders", "note", "varchar(100)")),
        Operation("mc0004-type-change", "Make a column NOT NULL and change its type",
            b => b.AlterColumn<string>("note", "orders", "varchar(60)", nullable: false,
                oldClrType: typeof(string), oldType: "varchar(100)", oldNullable: true)),
        Repeated("mc0004-repeated", "Make a column NOT NULL that already is, with the `defaultValue` that `migrations add` writes",
            b => SetNotNullWithDefault(b, "orders", "note", "varchar(100)")),
        Operation("mc0004-new-table", "Make a column of a table from the same migration NOT NULL", b =>
        {
            CreateOrderNotes(b);
            SetNotNull(b, "order_notes", "body", "varchar(100)");
        }),
        Operation("mc0004-inline", "Create a table with a NOT NULL column", b => CreateOrderNotes(b)),
        Organizational("mc0004-advice", "Backfill first, then a low-traffic window", "low-traffic window"),

        // MC0005
        ChangeType<int, long>("int-to-bigint", "quantity", "int", "bigint"),
        ChangeType<string, string>("varchar-longer-same-length-byte", "status", "varchar(50)", "varchar(60)"),
        ChangeType<string, string>("varchar-longer-next-length-byte", "status", "varchar(50)", "varchar(100)"),
        ChangeType<string, string>("varchar-shorter", "status", "varchar(50)", "varchar(40)"),
        ChangeType<decimal, decimal>("decimal-precision", "total", "decimal(10,2)", "decimal(12,2)"),
        ChangeType<int, int>("integer-alias", "quantity", "int", "integer"),
        ChangeType<decimal, decimal>("numeric-alias", "total", "decimal(10,2)", "numeric(10,2)"),
        ChangeType<int, DayOfWeek>("clr-type-only", "quantity", "int", "int") with { Title = "Change only the CLR type (`int` to an enum)" },
        Operation("mc0005-new-table", "Change the type of a column of a table from the same migration", b =>
        {
            CreateOrderNotes(b);
            b.AlterColumn<long>("order_id", "order_notes", "bigint", nullable: false, oldClrType: typeof(int), oldType: "int");
        }),
        Avoids("mc0005-advice-new-column", "Add a column of the new type, drop the old one later",
            "Add a new column of the target type",
            b => b.AddColumn<long>("extra", "orders", "bigint", nullable: true),
            b => b.DropColumn("quantity", "orders")),

        // MC0006
        Operation("mc0006-add-foreign-key", "Add a foreign key", b => AddForeignKey(b, "orders", "customer_id")),
        Operation("mc0006-new-child", "Add a foreign key from a new table to an existing one", b =>
        {
            CreateOrderNotes(b);
            AddForeignKey(b, "order_notes", "order_id");
        }) with { HasNoLighterWay = true },
        Operation("mc0006-new-child-filled", "Fill a new table from an existing one, then add its foreign key", b =>
        {
            CreateOrderNotes(b);
            b.Sql("INSERT INTO order_notes (id, order_id) SELECT id, customer_id FROM orders");
            AddForeignKey(b, "order_notes", "order_id");
        }),
        Operation("mc0006-new-tables", "Add a foreign key between two tables from the same migration", b =>
        {
            CreateOrderNotes(b);
            b.CreateTable("note_kinds", t => new { id = t.Column<int>("int", nullable: false) },
                constraints: t => t.PrimaryKey("pk_note_kinds", x => x.id));
            b.AddForeignKey("fk_order_notes_note_kinds", "order_notes", "order_id", "note_kinds", principalColumn: "id");
        }),
        Operation("mc0006-inline", "Create a table with a foreign key to an existing one",
            b => CreateOrderNotes(b, t => t.ForeignKey("fk_order_notes_customers", x => x.order_id, "customers", "id"))) with { HasNoLighterWay = true },
        Organizational("mc0006-advice", "A low-traffic window", "low-traffic window"),

        // MC0011
        Operation("mc0011-constant", "Add a NOT NULL column with a constant", b => b.AddColumn<int>(
            "extra", "orders", "int", nullable: false, defaultValue: 5)),
        AddWithDefault("current-timestamp", "datetime(6)", "CURRENT_TIMESTAMP(6)"),
        AddWithDefault("uuid", "char(36)", "(uuid())"),

        // MC0012
        Operation("mc0012-add-check", "Add a check constraint",
            b => b.AddCheckConstraint("ck_orders_quantity", "orders", "quantity >= 0")),
        Operation("mc0012-violated", "Add a check constraint that some rows break",
            b => b.AddCheckConstraint("ck_orders_quantity", "orders", "quantity < 0")),
        Operation("mc0012-new-table", "Add a check constraint to a table from the same migration", b =>
        {
            CreateOrderNotes(b);
            b.AddCheckConstraint("ck_order_notes_order_id", "order_notes", "order_id > 0");
        }),
        Operation("mc0012-inline", "Create a table with a check constraint",
            b => CreateOrderNotes(b, t => t.CheckConstraint("ck_order_notes_order_id", "order_id > 0"))),
        Organizational("mc0012-advice", "A low-traffic window", "low-traffic window"),
        MovesCost("mc0012-not-enforced", "Add the constraint `NOT ENFORCED`, then enforce it", "NOT ENFORCED only moves the cost",
            b => b.Sql("ALTER TABLE orders ADD CONSTRAINT ck_orders_quantity CHECK (quantity >= 0) NOT ENFORCED"),
            b => b.Sql("ALTER TABLE orders ALTER CHECK ck_orders_quantity ENFORCED")),

        // MC0013
        Operation("mc0013-stored", "Add a stored generated column", b => AddGenerated(b, "orders", "quantity * 2", stored: true)),
        Operation("mc0013-virtual", "Add a virtual generated column", b => AddGenerated(b, "orders", "quantity * 2", stored: false)),
        Operation("mc0013-new-table", "Add a stored generated column to a table from the same migration", b =>
        {
            CreateOrderNotes(b);
            AddGenerated(b, "order_notes", "order_id * 2", stored: true);
        }),
        Avoids("mc0013-advice-virtual", "Add a virtual generated column", "Use a VIRTUAL generated column",
            b => AddGenerated(b, "orders", "quantity * 2", stored: false)),
        Avoids("mc0013-advice-plain", "Add a plain column and backfill it", "add a plain column and backfill",
            b => b.AddColumn<int>("extra", "orders", "int", nullable: true)),

        // MC0014
        // MySQL wants an AUTO_INCREMENT column to be a key in the same statement. The provider writes that when
        // the column becomes the primary key, and it reads the key from the model.
        new LabCase("mc0014-identity", "Add an AUTO_INCREMENT column as the primary key", CaseRole.Operation,
            new LabMigration(b => b.Sql("ALTER TABLE orders DROP PRIMARY KEY"), Measured: false),
            new LabMigration(b => AddIdentityKey(b, "orders"), TargetModel: m => HasIdentityKey(m, "orders"))),
        new LabCase("mc0014-identity-as-scaffolded", "The same with the `defaultValue: 0` that `migrations add` writes", CaseRole.Operation,
            new LabMigration(b => b.Sql("ALTER TABLE orders DROP PRIMARY KEY"), Measured: false),
            new LabMigration(b => AddIdentityKey(b, "orders", defaultValue: 0), TargetModel: m => HasIdentityKey(m, "orders"))),
        Operation("mc0014-identity-without-key", "Add an AUTO_INCREMENT column that is not a key", b => AddIdentity(b, "orders")),
        new LabCase("mc0014-new-table", "Add an AUTO_INCREMENT key to a table from the same migration", CaseRole.Operation,
            new LabMigration(
                b =>
                {
                    CreateOrderNotes(b);
                    AddIdentityKey(b, "order_notes");
                },
                TargetModel: m => HasIdentityKey(m, "order_notes"))),
        Operation("mc0014-inline", "Create a table with an AUTO_INCREMENT column", b => b.CreateTable("order_notes", t => new
        {
            id = AutoIncrement(b, t.Column<int>("int", nullable: false)),
        }, constraints: t => t.PrimaryKey("pk_order_notes", x => x.id))),
        Reference("mc0014-raw", "Add an AUTO_INCREMENT column and its key in one statement",
            b => b.Sql("ALTER TABLE orders ADD extra int NOT NULL AUTO_INCREMENT, ADD UNIQUE KEY uq_orders_extra (extra)")),
        new LabCase("mc0014-advice-later", "Add a plain column, backfill it, then make it AUTO_INCREMENT", CaseRole.Advice,
            new LabMigration(b => b.AddColumn<int>("extra", "orders", "int", nullable: true)),
            Backfill,
            new LabMigration(b => b.Sql(
                "ALTER TABLE orders MODIFY extra int NOT NULL AUTO_INCREMENT, ADD UNIQUE KEY uq_orders_extra (extra)")))
        {
            Advice = AdviceKind.MovesCost,
            AdviceQuote = "backfilled first only moves the cost",
        },

        // MC0015
        Operation("mc0015-unique-constraint", "Add a unique constraint",
            b => b.AddUniqueConstraint("uq_orders_code", "orders", "code")),

        // MC0018
        Operation("mc0018-drop-index", "Drop an index", b => b.DropIndex("ix_orders_quantity", "orders")),
    ];

    private static LabCase ChangeType<TOld, TNew>(string slug, string column, string oldType, string newType) =>
        Operation($"mc0005-{slug}", $"Change `{oldType}` to `{newType}`", b => b.AlterColumn<TNew>(
            column, "orders", newType, nullable: false, oldClrType: typeof(TOld), oldType: oldType));

    private static LabCase AddWithDefault(string slug, string type, string sql) =>
        Operation($"mc0011-{slug}", $"Add a NOT NULL column with `{sql}`", b => b.AddColumn<object>(
            "extra", "orders", type, nullable: false, defaultValueSql: sql));

    private static void AddGenerated(MigrationBuilder b, string table, string sql, bool stored) =>
        b.AddColumn<int>("extra", table, "int", nullable: false, computedColumnSql: sql, stored: stored);

    private static void AddIdentity(MigrationBuilder b, string table, object? defaultValue = null) =>
        AutoIncrement(b, b.AddColumn<int>("extra", table, "int", nullable: false, defaultValue: defaultValue));

    private static OperationBuilder<AddColumnOperation> AutoIncrement(MigrationBuilder b, OperationBuilder<AddColumnOperation> column) =>
        b.ActiveProvider == Evidence.OracleProvider
            ? column.Annotation("MySQL:ValueGenerationStrategy", OracleIdentityColumn)
            : column.Annotation("MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.IdentityColumn);

    /// <summary>A build without Oracle's provider only compares the rules with its results, and they read the name.</summary>
    private static object OracleIdentityColumn =>
#if NET11_0_OR_GREATER
        "IdentityColumn";
#else
        MySql.EntityFrameworkCore.Metadata.MySQLValueGenerationStrategy.IdentityColumn;
#endif

    private static void AddIdentityKey(MigrationBuilder b, string table, object? defaultValue = null)
    {
        AddIdentity(b, table, defaultValue);
        b.AddPrimaryKey($"pk_{table}", table, "extra");
    }

    private static void HasIdentityKey(ModelBuilder model, string table) => model.Entity("Row", row =>
    {
        row.ToTable(table);
        if (table == "order_notes")
        {
            row.Property<int>("Id").HasColumnName("id").HasColumnType("int");
            row.Property<int>("OrderId").HasColumnName("order_id").HasColumnType("int");
            row.Property<string>("Body").HasColumnName("body").HasColumnType("varchar(100)");
        }

        row.Property<int>("Extra").HasColumnName("extra").HasColumnType("int");
        row.HasKey("Extra").HasName($"pk_{table}");
    });

    private static void CreateOrderNotes(MigrationBuilder b, Action<CreateTableBuilder<OrderNotes>>? constraints = null) =>
        b.CreateTable(
            "order_notes",
            t => new OrderNotes(
                t.Column<int>("int", nullable: false),
                t.Column<int>("int", nullable: false),
                t.Column<string>("varchar(100)", nullable: true)),
            constraints: constraints);
}
