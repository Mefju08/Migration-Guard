using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations.Builders;
using static MigrationGuard.LockLab.LabCase;

namespace MigrationGuard.LockLab;

/// <summary>What the lab measures on SQL Server, with the same tables as <see cref="PostgreSqlCases"/>.</summary>
public static partial class SqlServerCases
{
    /// <summary>"Online index operations can only be performed in Enterprise edition of SQL Server."</summary>
    internal const string NotInThisEditionError = "1712";

    internal const string Window = "in a maintenance window";

    /// <summary>Changes of a type that SQL Server makes without looking at the rows.</summary>
    internal static readonly (string From, string To)[] LightTypeChanges =
    [
        ("nvarchar(50)", "nvarchar(100)"), ("varchar(50)", "varchar(100)"), ("varbinary(50)", "varbinary(100)"),
        ("integer", "int"), ("decimal(10,2)", "decimal(10, 2)"), ("decimal", "decimal(18,0)"),
        ("datetime2", "datetime2(7)"), ("datetimeoffset", "datetimeoffset(7)"), ("time", "time(7)"),
        ("float", "float(53)"), ("real", "float(24)"),
        ("ntext", "nvarchar(max)"), ("text", "varchar(max)"), ("image", "varbinary(max)"),
    ];

    /// <summary>Every other one. The class of a change is made of both base types and of whether the length, the
    /// precision and the scale grow or shrink.</summary>
    internal static readonly (string From, string To)[] HeavyTypeChanges =
    [
        // Character and binary types.
        ("nvarchar(50)", "nvarchar(40)"), ("nvarchar(50)", "nvarchar(max)"), ("nvarchar(max)", "nvarchar(100)"),
        ("varchar(50)", "varchar(40)"), ("varchar(50)", "varchar(max)"), ("varchar(max)", "varchar(100)"),
        ("varbinary(50)", "varbinary(40)"), ("varbinary(50)", "varbinary(max)"), ("varbinary(max)", "varbinary(100)"),
        ("nchar(10)", "nchar(20)"), ("nchar(20)", "nchar(10)"), ("char(10)", "char(20)"), ("char(20)", "char(10)"),
        ("binary(10)", "binary(20)"), ("binary(20)", "binary(10)"),
        ("nvarchar(50)", "varchar(50)"), ("nvarchar(50)", "varchar(100)"), ("nvarchar(50)", "varchar(40)"), ("nvarchar(50)", "varchar(max)"),
        ("varchar(50)", "nvarchar(50)"), ("varchar(50)", "nvarchar(100)"), ("varchar(50)", "nvarchar(40)"), ("varchar(50)", "nvarchar(max)"),
        ("nvarchar(max)", "varchar(max)"), ("varchar(max)", "nvarchar(max)"), ("nvarchar(max)", "varchar(100)"), ("varchar(max)", "nvarchar(100)"),
        ("char(10)", "varchar(10)"), ("varchar(10)", "char(10)"), ("nchar(10)", "nvarchar(10)"), ("nvarchar(10)", "nchar(10)"),

        // Whole numbers.
        ("bit", "tinyint"), ("bit", "int"), ("tinyint", "bit"), ("int", "bit"),
        ("tinyint", "smallint"), ("tinyint", "int"), ("tinyint", "bigint"), ("smallint", "int"), ("smallint", "bigint"), ("int", "bigint"),
        ("bigint", "int"), ("bigint", "smallint"), ("bigint", "tinyint"), ("int", "smallint"), ("int", "tinyint"), ("smallint", "tinyint"),

        // Other numbers.
        ("decimal(10,2)", "numeric(10,2)"), ("numeric(10,2)", "decimal(10,2)"), ("numeric(10,2)", "numeric(12,2)"),
        ("decimal(10,2)", "decimal(12,2)"), ("decimal(10,2)", "decimal(18,2)"), ("decimal(10,2)", "decimal(28,2)"),
        ("decimal(10,2)", "decimal(12,4)"), ("decimal(10,2)", "decimal(10,4)"), ("decimal(10,2)", "decimal(8,2)"),
        ("decimal(28,2)", "decimal(10,2)"), ("decimal(10,2)", "decimal(10,0)"), ("decimal(10,2)", "decimal(12,0)"), ("decimal(10,2)", "decimal(8,4)"),
        ("int", "decimal(18,2)"), ("decimal(18,2)", "int"), ("bigint", "decimal(20,0)"), ("decimal(20,0)", "bigint"),
        ("int", "float"), ("float", "int"), ("int", "real"), ("real", "float"), ("float", "real"), ("float", "decimal(18,2)"), ("decimal(18,2)", "float"),
        ("money", "decimal(19,4)"), ("decimal(19,4)", "money"), ("smallmoney", "money"), ("money", "smallmoney"),

        // Date and time.
        ("datetime", "datetime2"), ("datetime2", "datetime"), ("datetime2", "datetimeoffset"), ("datetimeoffset", "datetime2"),
        ("datetime", "datetimeoffset"), ("datetimeoffset", "datetime"), ("smalldatetime", "datetime2"), ("smalldatetime", "datetime"),
        ("datetime", "date"), ("date", "datetime"), ("datetime2", "date"), ("date", "datetime2"), ("date", "datetimeoffset"),
        ("datetime2", "datetime2(0)"), ("datetime2(0)", "datetime2"), ("datetime2(6)", "datetime2(7)"), ("datetime2(7)", "datetime2(6)"),
        ("datetimeoffset", "datetimeoffset(0)"), ("datetimeoffset(0)", "datetimeoffset"), ("time", "time(0)"), ("time(0)", "time"),

        // To and from text.
        ("int", "nvarchar(50)"), ("nvarchar(50)", "int"), ("int", "varchar(50)"), ("varchar(50)", "int"),
        ("uniqueidentifier", "nvarchar(50)"), ("nvarchar(50)", "uniqueidentifier"), ("uniqueidentifier", "varchar(50)"), ("varchar(50)", "uniqueidentifier"),
        ("int", "nvarchar(max)"), ("bigint", "nvarchar(50)"), ("nvarchar(50)", "bigint"), ("bit", "nvarchar(50)"), ("nvarchar(50)", "bit"),
        ("decimal(18,2)", "nvarchar(50)"), ("nvarchar(50)", "decimal(18,2)"), ("nvarchar(50)", "float"),
        ("datetime2", "nvarchar(50)"), ("nvarchar(50)", "datetime2"), ("nvarchar(50)", "datetimeoffset"),
    ];

    /// <summary>Default expressions SQL Server evaluates once for the whole statement.</summary>
    private static readonly (string Slug, string Type, string Sql)[] RuntimeConstants =
    [
        ("getutcdate", "datetime2", "GETUTCDATE()"),
        ("getdate", "datetime2", "GETDATE()"),
        ("getdate-in-parentheses", "datetime2", "(getdate())"),
        ("current-timestamp", "datetime2", "CURRENT_TIMESTAMP"),
        ("sysdatetime", "datetime2", "SYSDATETIME()"),
        ("sysutcdatetime", "datetime2", "SYSUTCDATETIME()"),
        ("sysdatetimeoffset", "datetimeoffset", "SYSDATETIMEOFFSET()"),
        ("number", "int", "0"),
        ("number-in-parentheses", "int", "((0))"),
        ("negative-decimal", "decimal(18,2)", "-1.5"),
        ("text", "varchar(20)", "'new'"),
        ("unicode-text", "nvarchar(20)", "N'new'"),
    ];

    /// <summary>Default expressions SQL Server evaluates for every row.</summary>
    private static readonly (string Slug, string Type, string Sql)[] RowByRowDefaults =
    [
        ("newid", "uniqueidentifier", "NEWID()"),
        ("newsequentialid", "uniqueidentifier", "NEWSEQUENTIALID()"),
        ("next-value-for", "int", "NEXT VALUE FOR order_numbers"),
    ];

    /// <summary>A constant default for every built-in type of a fixed or limited length.</summary>
    private static readonly (string Type, string Sql)[] ConstantsByType =
    [
        ("bit", "0"), ("tinyint", "0"), ("smallint", "0"), ("bigint", "0"), ("decimal(18,2)", "0"), ("numeric(18,2)", "0"),
        ("money", "0"), ("smallmoney", "0"), ("float", "0"), ("real", "0"),
        ("date", "'2026-01-02'"), ("time", "'03:04:05'"), ("smalldatetime", "'2026-01-02'"), ("datetime", "'2026-01-02'"),
        ("datetime2", "'2026-01-02'"), ("datetimeoffset", "'2026-01-02'"),
        ("char(10)", "'new'"), ("varchar(100)", "'new'"), ("nchar(10)", "N'new'"), ("nvarchar(100)", "N'new'"),
        ("binary(10)", "0x01"), ("varbinary(100)", "0x01"), ("uniqueidentifier", "'00000000-0000-0000-0000-000000000000'"),
    ];

    /// <summary>The same for types the documentation excludes from the change of metadata only.</summary>
    private static readonly (string Type, string Sql)[] ConstantsOfExcludedTypes =
    [
        ("nvarchar(max)", "N'new'"), ("varchar(max)", "'new'"), ("varbinary(max)", "0x01"), ("xml", "N'<a/>'"),
        ("ntext", "N'new'"), ("text", "'new'"), ("image", "0x01"), ("hierarchyid", "'/1/'"), ("geography", "'POINT (1 2)'"), ("geometry", "'POINT (1 2)'"),
    ];

    public static IReadOnlyList<LabCase> All { get; } =
    [
        // MC0001, MC0002
        Operation("mc0001-drop-column", "Drop a column", b => b.DropColumn("note", "orders"))
            with { PreviousVersionQuery = "SELECT TOP (1) note FROM orders" },
        Operation("mc0001-drop-table", "Drop a table", b => b.DropTable("orders"))
            with { PreviousVersionQuery = "SELECT TOP (1) id FROM orders" },
        Organizational("mc0001-advice", "Two releases", "stop using the"),
        Operation("mc0002-rename-column", "Rename a column", b => b.RenameColumn("note", "orders", "remark"))
            with { PreviousVersionQuery = "SELECT TOP (1) note FROM orders" },
        Operation("mc0002-rename-table", "Rename a table", b => b.RenameTable("orders", newName: "purchases"))
            with { PreviousVersionQuery = "SELECT TOP (1) id FROM orders" },
        Organizational("mc0002-advice", "Two releases", "dual-write"),

        // MC0003
        Operation("mc0003-create-index", "Create an index", b => b.CreateIndex("ix_orders_note", "orders", "note")),
        Operation("mc0003-new-table", "Create an index on a table from the same migration", b =>
        {
            CreateOrderNotes(b);
            b.CreateIndex("ix_order_notes_order_id", "order_notes", "order_id");
        }),
        Operation("mc0003-online", "Create an index configured with `IsCreatedOnline()`", b => CreateIndexOnline(b, "orders", "note")),
        Operation("mc0003-online-new-table", "Create an online index on a table from the same migration", b =>
        {
            CreateOrderNotes(b);
            CreateIndexOnline(b, "order_notes", "order_id");
        }),
        Operation("mc0003-online-twice", "Create two online indexes in one migration", b =>
        {
            CreateIndexOnline(b, "orders", "note");
            CreateIndexOnline(b, "orders", "code");
        }),
        Operation("mc0003-online-after-add-column", "Add a nullable column, then create an online index on the same table", b =>
        {
            b.AddColumn<int>("extra", "orders", "int", nullable: true);
            CreateIndexOnline(b, "orders", "note");
        }),
        Operation("mc0003-online-after-other-table", "Add a nullable column to another table, then create an online index", b =>
        {
            b.AddColumn<int>("extra", "customers", "int", nullable: true);
            CreateIndexOnline(b, "orders", "note");
        }),
        Operation("mc0003-online-before-add-column", "Create an online index, then add a nullable column to the same table", b =>
        {
            CreateIndexOnline(b, "orders", "note");
            b.AddColumn<int>("extra", "orders", "int", nullable: true);
        }),
        Operation("mc0003-online-after-new-table", "Create a table, then an online index on an existing one", b =>
        {
            CreateOrderNotes(b);
            CreateIndexOnline(b, "orders", "note");
        }),
        Operation("mc0003-online-after-new-child", "Create a table with a foreign key to an existing one, then an online index on that one", b =>
        {
            CreateOrderNotes(b, t => t.ForeignKey("fk_order_notes_orders", x => x.order_id, "orders", "id"));
            CreateIndexOnline(b, "orders", "note");
        }),
        Operation("mc0003-online-after-lock-timeout", "Set a lock timeout, then create an online index", b =>
        {
            b.Sql("SET LOCK_TIMEOUT 5000");
            CreateIndexOnline(b, "orders", "note");
        }),
        Operation("mc0003-online-after-insert", "Insert a row into another table, then create an online index", b =>
        {
            b.InsertData("customers", ["id", "name"], ["int", "nvarchar(50)"], [1000, "new"]);
            CreateIndexOnline(b, "orders", "note");
        }),
        Operation("mc0003-online-after-update", "Update every row, then create an online index on the same table", b =>
        {
            b.Sql("UPDATE orders SET note = 'new'");
            CreateIndexOnline(b, "orders", "note");
        }),
        Online("mc0003-advice-online", "An index configured with `IsCreatedOnline()`, alone in its migration", "leave it alone in its migration",
            b => CreateIndexOnline(b, "orders", "note")),
        Online("mc0003-advice-raw", "`CREATE INDEX … WITH (ONLINE = ON)` as raw SQL outside of the transaction", "or use raw SQL with suppressTransaction: true",
            b => b.Sql("CREATE INDEX ix_orders_note ON orders (note) WITH (ONLINE = ON)", suppressTransaction: true)),
        Online("mc0003-advice-raw-unique", "The same with `UNIQUE`", "or use raw SQL with suppressTransaction: true",
            b => b.Sql("CREATE UNIQUE INDEX ix_orders_note ON orders (note) WITH (ONLINE = ON)", suppressTransaction: true)),
        Online("mc0003-advice-raw-filtered", "The same with `UNIQUE` and `WHERE … IS NOT NULL`", "or use raw SQL with suppressTransaction: true",
            b => b.Sql("CREATE UNIQUE INDEX ix_orders_note ON orders (note) WHERE note IS NOT NULL WITH (ONLINE = ON)", suppressTransaction: true)),
        Online("mc0003-advice-raw-include", "The same with `NONCLUSTERED` and `INCLUDE`", "or use raw SQL with suppressTransaction: true",
            b => b.Sql("CREATE NONCLUSTERED INDEX ix_orders_note ON orders (note) INCLUDE (code) WITH (ONLINE = ON)", suppressTransaction: true)),
        Online("mc0003-advice-raw-in-transaction", "The same as `CREATE INDEX`, alone in its migration", "leave it alone in its migration",
            b => b.Sql("CREATE INDEX ix_orders_note ON orders (note) WITH (ONLINE = ON)")),
        Organizational("mc0003-advice-window", "A maintenance window in the other editions", Window),

        // MC0004
        Operation("mc0004-set-not-null", "Make a column NOT NULL", b => SetNotNull(b, "orders", "note", "nvarchar(100)")),
        Operation("mc0004-as-scaffolded", "The same with the `defaultValue` that `migrations add` writes",
            b => SetNotNullWithDefault(b, "orders", "note", "nvarchar(100)")),
        Repeated("mc0004-repeated", "Make a column NOT NULL that already is, with the `defaultValue` that `migrations add` writes",
            b => SetNotNullWithDefault(b, "orders", "note", "nvarchar(100)")),
        Operation("mc0004-new-table", "Make a column of a table from the same migration NOT NULL", b =>
        {
            CreateOrderNotes(b);
            SetNotNull(b, "order_notes", "body", "nvarchar(100)");
        }),
        Operation("mc0004-drop-not-null", "Make a column nullable", b => b.AlterColumn<int>(
            "code", "orders", "int", nullable: true, oldClrType: typeof(int), oldType: "int")),
        Online("mc0004-advice-online", "`ALTER COLUMN … NOT NULL WITH (ONLINE = ON)`, alone in its migration", "ALTER COLUMN ... WITH (ONLINE = ON)",
            b => b.Sql("ALTER TABLE orders ALTER COLUMN note nvarchar(100) NOT NULL WITH (ONLINE = ON)")),
        Online("mc0004-advice-online-raw", "The same outside of the transaction", "as raw SQL with suppressTransaction: true",
            b => b.Sql("ALTER TABLE orders ALTER COLUMN note nvarchar(100) NOT NULL WITH (ONLINE = ON)", suppressTransaction: true)),
        Organizational("mc0004-advice-window", "A maintenance window in the other editions", Window),

        // MC0005
        .. LightTypeChanges.Concat(HeavyTypeChanges).Select(change => ChangeType(change.From, change.To)),
        Operation("mc0005-clr-type-only", "Change only the CLR type (`int` to an enum)", b => b.AlterColumn<DayOfWeek>(
            "code", "orders", "int", nullable: false, oldClrType: typeof(int), oldType: "int")),
        Operation("mc0005-new-table", "Change the type of a column of a table from the same migration", b =>
        {
            CreateOrderNotes(b);
            b.AlterColumn<long>("order_id", "order_notes", "bigint", nullable: false, oldClrType: typeof(int), oldType: "int");
        }),
        .. HeavyTypeChanges.Select(change => ChangeTypeOnline(change.From, change.To)),
        Online("mc0005-online-nullable", "Change a nullable column from `nvarchar(100)` to `nvarchar(max)` with `ONLINE = ON`", "ALTER COLUMN ... WITH (ONLINE = ON)",
            b => b.Sql("ALTER TABLE orders ALTER COLUMN note nvarchar(max) NULL WITH (ONLINE = ON)")),
        Avoids("mc0005-new-column", "Add a column of the new type, drop the old one later", "Add a new column of the target type",
            b => b.AddColumn<long>("extra", "orders", "bigint", nullable: true),
            b => b.DropColumn("code", "orders")),

        // MC0006
        Operation("mc0006-add-foreign-key", "Add a foreign key", b => AddForeignKey(b, "orders", "customer_id")),
        Operation("mc0006-new-child", "Add a foreign key from a new table to an existing one", b =>
        {
            CreateOrderNotes(b);
            AddForeignKey(b, "order_notes", "order_id");
        }) with { HasNoLighterWay = true },
        Operation("mc0006-new-tables", "Add a foreign key between two tables from the same migration", b =>
        {
            CreateOrderNotes(b);
            b.CreateTable("note_kinds", t => new { id = t.Column<int>("int", nullable: false) },
                constraints: t => t.PrimaryKey("pk_note_kinds", x => x.id));
            b.AddForeignKey("fk_order_notes_note_kinds", "order_notes", "order_id", "note_kinds", principalColumn: "id");
        }),
        Operation("mc0006-inline", "Create a table with a foreign key to an existing one",
            b => CreateOrderNotes(b, t => t.ForeignKey("fk_order_notes_customers", x => x.order_id, "customers", "id"))) with { HasNoLighterWay = true },
        MovesCost("mc0006-advice", "`WITH NOCHECK`, then `WITH CHECK CHECK CONSTRAINT` in the next migration", "this second step takes the same lock and reads every row",
            b => b.Sql("ALTER TABLE orders WITH NOCHECK ADD CONSTRAINT fk_orders_customers FOREIGN KEY (customer_id) REFERENCES customers (id)"),
            b => b.Sql("ALTER TABLE orders WITH CHECK CHECK CONSTRAINT fk_orders_customers")),

        // MC0011
        Operation("mc0011-constant", "Add a NOT NULL column with a constant", b => b.AddColumn<int>(
            "extra", "orders", "int", nullable: false, defaultValue: 5)),
        .. RuntimeConstants.Concat(RowByRowDefaults).Select(d => AddWithDefault(d.Slug, d.Type, d.Sql)),
        .. ConstantsByType.Concat(ConstantsOfExcludedTypes).Select(c => AddWithDefault($"type-{Slug(c.Type)}", c.Type, c.Sql)),
        Operation("mc0011-rowversion", "Add a `rowversion` column", b => b.AddColumn<byte[]>(
            "extra", "orders", "rowversion", rowVersion: true, nullable: false, defaultValue: Array.Empty<byte>())),
        .. new[] { ("json", "'{}'"), ("vector(3)", "'[1,2,3]'") }.Select(c => AddWithDefault($"type-{Slug(c.Item1)}", c.Item1, c.Item2)
            with { Role = CaseRole.Reference, MinServerMajor = 2025 }),
        Operation("mc0011-nullable", "Add a nullable column with a default", b => b.AddColumn<int>(
            "extra", "orders", "int", nullable: true, defaultValue: 5)),
        Reference("mc0011-converted-date", "Add a NOT NULL column with `CONVERT(date, GETDATE())`", b => b.AddColumn<DateTime>(
            "extra", "orders", "date", nullable: false, defaultValueSql: "CONVERT(date, GETDATE())")),
        Operation("mc0011-new-table", "Add a NOT NULL column with `NEWID()` to a table from the same migration", b =>
        {
            CreateOrderNotes(b);
            b.AddColumn<Guid>("extra", "order_notes", "uniqueidentifier", nullable: false, defaultValueSql: "NEWID()");
        }),
        new LabCase("mc0011-advice-nullable-first", "Add the column nullable, backfill it, then make it NOT NULL", CaseRole.Advice,
            new LabMigration(b => b.AddColumn<int>("extra", "orders", "int", nullable: true)),
            Backfill,
            new LabMigration(b => SetNotNull(b, "orders", "extra", "int")))
        {
            Advice = AdviceKind.MovesCost,
            AdviceQuote = "that last step reads every row",
        },

        // MC0012
        Operation("mc0012-add-check", "Add a check constraint",
            b => b.AddCheckConstraint("ck_orders_quantity", "orders", "quantity >= 0")),
        Operation("mc0012-new-table", "Add a check constraint to a table from the same migration", b =>
        {
            CreateOrderNotes(b);
            b.AddCheckConstraint("ck_order_notes_order_id", "order_notes", "order_id > 0");
        }),
        Operation("mc0012-inline", "Create a table with a check constraint",
            b => CreateOrderNotes(b, t => t.CheckConstraint("ck_order_notes_order_id", "order_id > 0"))),
        MovesCost("mc0012-advice", "`WITH NOCHECK`, then `WITH CHECK CHECK CONSTRAINT` in the next migration", "this second step takes the same lock and reads every row",
            b => b.Sql("ALTER TABLE orders WITH NOCHECK ADD CONSTRAINT ck_orders_quantity CHECK (quantity >= 0)"),
            b => b.Sql("ALTER TABLE orders WITH CHECK CHECK CONSTRAINT ck_orders_quantity")),

        // MC0013
        Operation("mc0013-stored", "Add a persisted computed column", b => AddComputed(b, "orders", "quantity * 2", stored: true)),
        Operation("mc0013-not-persisted", "Add a computed column that is not persisted", b => AddComputed(b, "orders", "quantity * 2", stored: false)),
        Operation("mc0013-new-table", "Add a persisted computed column to a table from the same migration", b =>
        {
            CreateOrderNotes(b);
            AddComputed(b, "order_notes", "order_id * 2", stored: true);
        }),
        Operation("mc0013-inline", "Create a table with a persisted computed column", b => b.CreateTable("order_notes", t => new
        {
            id = t.Column<int>("int", nullable: false),
            extra = t.Column<int>("int", nullable: false, computedColumnSql: "id * 2", stored: true),
        })),
        Avoids("mc0013-plain", "Add a plain nullable column", "add a plain nullable column", b => b.AddColumn<int>("extra", "orders", "int", nullable: true)),

        // MC0014
        Operation("mc0014-identity", "Add an identity column", b => AddIdentity(b, "orders", "SqlServer:Identity", "1, 1")),
        Operation("mc0014-identity-strategy", "The same with the older annotation `SqlServer:ValueGenerationStrategy`",
            b => AddIdentity(b, "orders", "SqlServer:ValueGenerationStrategy", SqlServerValueGenerationStrategy.IdentityColumn)),
        Operation("mc0014-sequence-hilo", "Add a column with `SqlServer:ValueGenerationStrategy` = `SequenceHiLo` that is nullable",
            b => b.AddColumn<int>("extra", "orders", "int", nullable: true)
                .Annotation("SqlServer:ValueGenerationStrategy", SqlServerValueGenerationStrategy.SequenceHiLo)),
        Operation("mc0014-new-table", "Add an identity column to a table from the same migration", b =>
        {
            b.CreateTable("order_notes", t => new { order_id = t.Column<int>("int", nullable: false) });
            AddIdentity(b, "order_notes", "SqlServer:Identity", "1, 1");
        }),
        Operation("mc0014-inline", "Create a table with an identity column", b => b.CreateTable("order_notes", t => new
        {
            id = t.Column<int>("int", nullable: false).Annotation("SqlServer:Identity", "1, 1"),
        })),
        new LabCase("mc0014-sequence", "Add a nullable column with `DEFAULT NEXT VALUE FOR` a sequence, backfill it, then make it NOT NULL", CaseRole.Advice,
            new LabMigration(b => b.AddColumn<int>("extra", "orders", "int", nullable: true, defaultValueSql: "NEXT VALUE FOR order_numbers")),
            Backfill,
            new LabMigration(b => SetNotNull(b, "orders", "extra", "int")))
        {
            Advice = AdviceKind.MovesCost,
            AdviceQuote = "DEFAULT NEXT VALUE FOR a sequence",
        },

        // MC0015
        Operation("mc0015-unique-constraint", "Add a unique constraint",
            b => b.AddUniqueConstraint("uq_orders_code", "orders", "code")),
        Operation("mc0015-new-table", "Add a unique constraint to a table from the same migration", b =>
        {
            CreateOrderNotes(b);
            b.AddUniqueConstraint("uq_order_notes_order_id", "order_notes", "order_id");
        }),
        Operation("mc0015-inline", "Create a table with a unique constraint",
            b => CreateOrderNotes(b, t => t.UniqueConstraint("uq_order_notes_order_id", x => x.order_id))),
        Online("mc0015-online", "`ADD CONSTRAINT … UNIQUE … WITH (ONLINE = ON)`, alone in its migration", "UNIQUE (...) WITH (ONLINE = ON)",
            b => b.Sql("ALTER TABLE orders ADD CONSTRAINT uq_orders_code UNIQUE (code) WITH (ONLINE = ON)")),
        Online("mc0015-online-raw", "The same outside of the transaction", "as raw SQL with suppressTransaction: true",
            b => b.Sql("ALTER TABLE orders ADD CONSTRAINT uq_orders_code UNIQUE (code) WITH (ONLINE = ON)", suppressTransaction: true)),

        // MC0018. ONLINE is only for clustered indexes there, and EF Core does not drop those.
        Operation("mc0018-drop-index", "Drop an index", b => b.DropIndex("ix_orders_quantity", "orders")) with { HasNoLighterWay = true },
        Operation("mc0018-new-table", "Drop an index of a table from the same migration", b =>
        {
            CreateOrderNotes(b);
            b.CreateIndex("ix_order_notes_order_id", "order_notes", "order_id");
            b.DropIndex("ix_order_notes_order_id", "order_notes");
        }),
    ];

    internal static string ChangeTypeId(string from, string to) => $"mc0005-{Slug(from)}-to-{Slug(to)}";

    /// <summary>An advice for the editions with online operations; the rule says how it fails in the others.</summary>
    private static LabCase Online(string id, string title, string quote, Action<MigrationBuilder> up) =>
        Avoids(id, title, quote, up) with { AnnouncedError = NotInThisEditionError };

    private static LabCase ChangeType(string from, string to) =>
        WithColumnToChange(from, to, Operation(ChangeTypeId(from, to), $"Change `{from}` to `{to}`", b => b.AlterColumn<object>(
            "value", "orders", to, nullable: false, oldClrType: typeof(object), oldType: from)));

    private static LabCase ChangeTypeOnline(string from, string to) =>
        WithColumnToChange(from, to, Online($"{ChangeTypeId(from, to)}-online", $"Change `{from}` to `{to}` with `ONLINE = ON`", "ALTER COLUMN ... WITH (ONLINE = ON)",
            b => b.Sql($"ALTER TABLE orders ALTER COLUMN value {to} NOT NULL WITH (ONLINE = ON)")));

    private static LabCase WithColumnToChange(string from, string to, LabCase labCase) =>
        labCase with { ExtraColumn = new(from, ValueFor(from, to)) };

    /// <summary>A value of the old type that fits into the new one.</summary>
    private static string ValueFor(string from, string to) => BaseTypeOf(from) switch
    {
        "bit" => "n % 2",
        "tinyint" or "smallint" or "int" or "integer" or "bigint" or "decimal" or "numeric" or "money" or "smallmoney" or "float" or "real" => "n % 100",
        "date" or "datetime" or "smalldatetime" or "datetime2" or "datetimeoffset" => "'2026-01-02'",
        "time" => "'03:04:05'",
        "uniqueidentifier" => "NEWID()",
        "binary" or "varbinary" or "image" => "CAST(n AS binary(4))",
        _ => BaseTypeOf(to) switch
        {
            "uniqueidentifier" => "CAST(NEWID() AS varchar(36))",
            "datetime2" or "datetimeoffset" => "'2026-01-02'",
            "bit" => "CAST(n % 2 AS varchar(1))",
            _ => "CAST(n % 100 AS varchar(2))",
        },
    };

    private static string BaseTypeOf(string type) => type.Split('(')[0];

    /// <summary><c>decimal-10-2</c> for <c>decimal(10,2)</c>; a space counts, because both spellings are a case.</summary>
    private static string Slug(string type) =>
        NotInSlug().Replace(type.Replace(", ", "-space-", StringComparison.Ordinal), "-").Trim('-');

    [GeneratedRegex("[^a-z0-9]+")]
    private static partial Regex NotInSlug();

    private static LabCase AddWithDefault(string slug, string type, string sql) =>
        Operation($"mc0011-{slug}", $"Add a NOT NULL `{type}` column with `{sql}`", b => b.AddColumn<object>(
            "extra", "orders", type, nullable: false, defaultValueSql: sql));

    private static void CreateIndexOnline(MigrationBuilder b, string table, string column) =>
        b.CreateIndex($"ix_{table}_{column}", table, column).Annotation("SqlServer:Online", true);

    private static void AddComputed(MigrationBuilder b, string table, string sql, bool stored) =>
        b.AddColumn<int>("extra", table, "int", nullable: false, computedColumnSql: sql, stored: stored);

    private static void AddIdentity(MigrationBuilder b, string table, string annotation, object value) =>
        b.AddColumn<int>("extra", table, "int", nullable: false, defaultValue: 0).Annotation(annotation, value);

    private static void CreateOrderNotes(MigrationBuilder b, Action<CreateTableBuilder<OrderNotes>>? constraints = null) =>
        b.CreateTable(
            "order_notes",
            t => new OrderNotes(
                t.Column<int>("int", nullable: false),
                t.Column<int>("int", nullable: false),
                t.Column<string>("nvarchar(100)", nullable: true)),
            constraints: constraints);
}
