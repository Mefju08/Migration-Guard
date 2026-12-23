using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations.Builders;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;
using static MigrationGuard.LockLab.LabCase;

namespace MigrationGuard.LockLab;

/// <summary>
/// What the lab measures on PostgreSQL. <c>orders</c> is the table that grows, <c>customers</c> its parent;
/// <c>order_notes</c> is created by the case itself (see <see cref="PostgreSqlLab"/> for the schema).
/// </summary>
public static class PostgreSqlCases
{
    /// <summary>What MC0004 advises: only the validation reads the rows, under a weaker lock.</summary>
    private static LabMigration[] MakeNotNull(string column) =>
    [
        new(b => b.Sql($"ALTER TABLE orders ADD CONSTRAINT ck_orders_{column} CHECK ({column} IS NOT NULL) NOT VALID")),
        new(b => b.Sql($"ALTER TABLE orders VALIDATE CONSTRAINT ck_orders_{column}")),
        new(b =>
        {
            b.Sql($"ALTER TABLE orders ALTER COLUMN {column} SET NOT NULL");
            b.Sql($"ALTER TABLE orders DROP CONSTRAINT ck_orders_{column}");
        }),
    ];

    /// <summary>Default expressions PostgreSQL evaluates once: no rewrite.</summary>
    private static readonly (string Slug, string Type, string Sql)[] StableDefaults =
    [
        ("now", "timestamp with time zone", "now()"),
        ("current-timestamp", "timestamp with time zone", "CURRENT_TIMESTAMP"),
        ("current-date", "date", "CURRENT_DATE"),
        ("transaction-timestamp", "timestamp with time zone", "transaction_timestamp()"),
        ("statement-timestamp", "timestamp with time zone", "statement_timestamp()"),
        ("now-at-utc", "timestamp without time zone", "now() AT TIME ZONE 'utc'"),
        ("current-timestamp-at-utc", "timestamp without time zone", "CURRENT_TIMESTAMP AT TIME ZONE 'utc'"),
        ("number", "integer", "0"),
        ("negative-decimal", "numeric", "-1.5"),
        ("true", "boolean", "true"),
        ("false", "boolean", "false"),
        ("text", "text", "'new'"),
        ("cast-text", "text", "'new'::text"),
        ("cast-jsonb", "jsonb", "'{}'::jsonb"),
        ("cast-uuid", "uuid", "'00000000-0000-0000-0000-000000000000'::uuid"),
        ("cast-date", "date", "'2026-01-01'::date"),
        ("cast-timestamp", "timestamp without time zone", "'2026-01-01'::timestamp"),
        ("cast-timestamptz", "timestamp with time zone", "'2026-01-01'::timestamptz"),
        ("cast-interval", "interval", "'1 day'::interval"),
        ("cast-numeric", "numeric", "'1.5'::numeric"),
        ("cast-int-array", "integer[]", "'{}'::int[]"),
        ("cast-integer-array", "integer[]", "'{}'::integer[]"),
        ("cast-text-array", "text[]", "'{}'::text[]"),
        ("cast-uuid-array", "uuid[]", "'{}'::uuid[]"),
    ];

    /// <summary>Default expressions PostgreSQL evaluates for every row: a rewrite.</summary>
    private static readonly (string Slug, string Type, string Sql, int MinServerMajor)[] VolatileDefaults =
    [
        ("clock-timestamp", "timestamp with time zone", "clock_timestamp()", 0),
        ("gen-random-uuid", "uuid", "gen_random_uuid()", 0),
        ("uuidv7", "uuid", "uuidv7()", 18),
        ("random", "double precision", "random()", 0),
        ("nextval", "bigint", "nextval('order_numbers')", 0),
        ("nextval-regclass", "bigint", "nextval('order_numbers'::regclass)", 0),
    ];

    public static IReadOnlyList<LabCase> All { get; } =
    [
        // MC0001, MC0002
        Operation("mc0001-drop-column", "Drop a column", b => b.DropColumn("note", "orders"))
            with { PreviousVersionQuery = "SELECT note FROM orders LIMIT 1" },
        Operation("mc0001-drop-table", "Drop a table", b => b.DropTable("orders"))
            with { PreviousVersionQuery = "SELECT id FROM orders LIMIT 1" },
        Organizational("mc0001-advice", "Two releases", "stop using the"),
        Operation("mc0002-rename-column", "Rename a column", b => b.RenameColumn("note", "orders", "remark"))
            with { PreviousVersionQuery = "SELECT note FROM orders LIMIT 1" },
        Operation("mc0002-rename-table", "Rename a table", b => b.RenameTable("orders", newName: "purchases"))
            with { PreviousVersionQuery = "SELECT id FROM orders LIMIT 1" },
        Organizational("mc0002-advice", "Two releases", "dual-write"),

        // MC0003
        Operation("mc0003-create-index", "Create an index", b => b.CreateIndex("ix_orders_note", "orders", "note")),
        Operation("mc0003-create-index-concurrently", "Create an index configured with `IsCreatedConcurrently()`",
            b => b.CreateIndex("ix_orders_note", "orders", "note").Annotation("Npgsql:CreatedConcurrently", true)),
        Operation("mc0003-new-table", "Create an index on a table from the same migration", b =>
        {
            CreateOrderNotes(b);
            b.CreateIndex("ix_order_notes_body", "order_notes", "body");
        }),
        Avoids("mc0003-advice-concurrently", "`CREATE INDEX CONCURRENTLY` as raw SQL", "CREATE INDEX CONCURRENTLY",
            b => b.Sql("CREATE INDEX CONCURRENTLY ix_orders_note ON orders (note)", suppressTransaction: true)),

        // MC0004
        Operation("mc0004-set-not-null", "Make a column NOT NULL", b => SetNotNull(b, "orders", "note", "text")),
        Operation("mc0004-new-table", "Make a column of a table from the same migration NOT NULL", b =>
        {
            CreateOrderNotes(b);
            SetNotNull(b, "order_notes", "body", "text");
        }),
        Operation("mc0004-drop-not-null", "Make a column nullable", b => b.AlterColumn<int>(
            "quantity", "orders", "integer", nullable: true, oldClrType: typeof(int), oldType: "integer")),
        Repeated("mc0004-repeated", "Make a column NOT NULL that already is", b => SetNotNull(b, "orders", "note", "text")),
        Repeated("mc0004-repeated-with-default", "The same for two columns, with the `defaultValue` that `migrations add` writes", b =>
        {
            SetNotNullWithDefault(b, "orders", "note", "text");
            SetNotNullWithDefault(b, "orders", "description", "text");
        }),
        Reference("mc0004-one-migration", "`NOT VALID` and `VALIDATE CONSTRAINT` in one migration", b =>
            {
                b.Sql("ALTER TABLE orders ADD CONSTRAINT ck_orders_note CHECK (note IS NOT NULL) NOT VALID");
                b.Sql("ALTER TABLE orders VALIDATE CONSTRAINT ck_orders_note");
                b.Sql("ALTER TABLE orders ALTER COLUMN note SET NOT NULL");
                b.Sql("ALTER TABLE orders DROP CONSTRAINT ck_orders_note");
            }),
        new LabCase("mc0004-advice", "`NOT VALID`, `VALIDATE CONSTRAINT` and `SET NOT NULL` in three migrations",
            CaseRole.Advice, MakeNotNull("note"))
        {
            Advice = AdviceKind.Avoids,
            AdviceQuote = "VALIDATE CONSTRAINT in the next migration (weaker lock), then SET NOT NULL and drop the CHECK in the one after it",
        },

        // MC0005
        ChangeType<int, long>("int-to-bigint", "quantity", "integer", "bigint"),
        ChangeType<string, string>("varchar-longer", "status", "character varying(50)", "character varying(100)"),
        ChangeType<string, string>("varchar-shorter", "status", "character varying(50)", "character varying(40)"),
        ChangeType<string, string>("varchar-to-text", "status", "character varying(50)", "text"),
        ChangeType<string, string>("text-to-unlimited-varchar", "description", "text", "character varying"),
        ChangeType<string, string>("text-to-varchar", "description", "text", "character varying(100)"),
        ChangeType<decimal, decimal>("numeric-precision", "total", "numeric(10,2)", "numeric(12,2)"),
        ChangeType<decimal, decimal>("numeric-scale", "total", "numeric(10,2)", "numeric(12,4)"),
        ChangeType<DateTime, DateTime>("timestamptz-to-timestamp", "created_at", "timestamp with time zone", "timestamp without time zone")
            with { Variants = TimeZones },
        ChangeType<DateTime, DateTime>("timestamp-to-timestamptz", "local_at", "timestamp without time zone", "timestamp with time zone")
            with { Variants = TimeZones },
        ChangeType<DateTime, DateTime>("timestamptz-to-shorter-timestamp", "created_at", "timestamp with time zone", "timestamp(3) without time zone")
            with { Variants = TimeZones },
        ChangeType<DateTime, DateTime>("timestamptz-to-timestamp-6", "created_at", "timestamp with time zone", "timestamp(6) without time zone")
            with { Variants = TimeZones },
        ChangeType<DateTime, DateTime>("timestamptz-6", "created_at", "timestamp with time zone", "timestamp(6) with time zone"),
        Reference("mc0005-time-zone-in-migration", "Set the time zone to UTC in the migration, then change `timestamp with time zone` to `timestamp without time zone`", b =>
        {
            b.Sql("SET LOCAL TIME ZONE 'UTC'");
            b.AlterColumn<DateTime>("created_at", "orders", "timestamp without time zone", nullable: false,
                oldClrType: typeof(DateTime), oldType: "timestamp with time zone");
        }) with { Variants = TimeZones },
        ChangeType<int, int>("integer-alias", "quantity", "int", "integer"),
        ChangeType<int, DayOfWeek>("clr-type-only", "quantity", "integer", "integer") with { Title = "Change only the CLR type (`int` to an enum)" },
        Operation("mc0005-new-table", "Change the type of a column of a table from the same migration", b =>
        {
            CreateOrderNotes(b);
            b.AlterColumn<long>("order_id", "order_notes", "bigint", nullable: false, oldClrType: typeof(int), oldType: "integer");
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
            b.CreateTable("note_kinds", t => new { id = t.Column<int>("integer", nullable: false) },
                constraints: t => t.PrimaryKey("pk_note_kinds", x => x.id));
            b.AddForeignKey("fk_order_notes_note_kinds", "order_notes", "order_id", "note_kinds", principalColumn: "id");
        }),
        Operation("mc0006-inline", "Create a table with a foreign key to an existing one",
            b => CreateOrderNotes(b, t => t.ForeignKey("fk_order_notes_customers", x => x.order_id, "customers", "id"))) with { HasNoLighterWay = true },
        Reference("mc0006-one-migration", "`NOT VALID` and `VALIDATE CONSTRAINT` in one migration", b =>
            {
                b.Sql(ForeignKeyNotValid);
                b.Sql("ALTER TABLE orders VALIDATE CONSTRAINT fk_orders_customers");
            }),
        Avoids("mc0006-advice", "`NOT VALID` and `VALIDATE CONSTRAINT` in two migrations",
            "VALIDATE CONSTRAINT (SHARE UPDATE EXCLUSIVE) in the next migration",
            b => b.Sql(ForeignKeyNotValid),
            b => b.Sql("ALTER TABLE orders VALIDATE CONSTRAINT fk_orders_customers")),

        // MC0011
        Operation("mc0011-constant", "Add a NOT NULL column with a constant", b => b.AddColumn<int>(
            "extra", "orders", "integer", nullable: false, defaultValue: 5)),
        .. StableDefaults.Select(d => AddWithDefault(d.Slug, d.Type, d.Sql)),
        .. VolatileDefaults.Select(d => AddWithDefault(d.Slug, d.Type, d.Sql) with { MinServerMajor = d.MinServerMajor }),
        AddWithDefault("own-function", "integer", "order_default()") with
        {
            // PL/pgSQL, because PostgreSQL inlines a simple SQL function and then sees no function at all.
            Variants =
            [
                new("the function is STABLE", "CREATE FUNCTION order_default() RETURNS integer LANGUAGE plpgsql STABLE AS 'BEGIN RETURN 1; END'"),
                new("the function is VOLATILE", "CREATE FUNCTION order_default() RETURNS integer LANGUAGE plpgsql VOLATILE AS 'BEGIN RETURN 1; END'"),
            ],
        },
        Reference("mc0011-now-plus-interval", "Add a NOT NULL column with `now() + interval '1 day'`", b => b.AddColumn<DateTime>(
            "extra", "orders", "timestamp with time zone", nullable: false, defaultValueSql: "now() + interval '1 day'")),
        Operation("mc0011-new-table", "Add a NOT NULL column with `clock_timestamp()` to a table from the same migration", b =>
        {
            CreateOrderNotes(b);
            b.AddColumn<DateTime>("extra", "order_notes", "timestamp with time zone", nullable: false, defaultValueSql: "clock_timestamp()");
        }),
        new LabCase("mc0011-advice-nullable-first", "Add the column nullable, set the default, backfill, then make it NOT NULL with a validated check", CaseRole.Advice,
        [
            new(b =>
            {
                b.AddColumn<int>("extra", "orders", "integer", nullable: true);
                b.Sql("ALTER TABLE orders ALTER COLUMN extra SET DEFAULT nextval('order_numbers')");
            }),
            Backfill,
            .. MakeNotNull("extra"),
        ])
        {
            Advice = AdviceKind.Avoids,
            AdviceQuote = "set the default, backfill in batches, then make it NOT NULL the way MC0004 describes",
        },
        new LabCase("mc0011-plain-not-null", "Add the column nullable, backfill it, then a plain `SET NOT NULL`", CaseRole.Reference,
            new LabMigration(b => b.AddColumn<int>("extra", "orders", "integer", nullable: true)),
            Backfill,
            new LabMigration(b => SetNotNull(b, "orders", "extra", "integer"))),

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
        Reference("mc0012-one-migration", "`NOT VALID` and `VALIDATE CONSTRAINT` in one migration", b =>
            {
                b.Sql(CheckNotValid);
                b.Sql("ALTER TABLE orders VALIDATE CONSTRAINT ck_orders_quantity");
            }),
        Avoids("mc0012-advice", "`NOT VALID` and `VALIDATE CONSTRAINT` in two migrations",
            "VALIDATE CONSTRAINT (SHARE UPDATE EXCLUSIVE) in the next migration",
            b => b.Sql(CheckNotValid),
            b => b.Sql("ALTER TABLE orders VALIDATE CONSTRAINT ck_orders_quantity")),

        // MC0013
        Operation("mc0013-stored", "Add a stored generated column", b => b.AddColumn<int>(
            "extra", "orders", "integer", nullable: false, computedColumnSql: "quantity * 2", stored: true)),
        Operation("mc0013-new-table", "Add a stored generated column to a table from the same migration", b =>
        {
            CreateOrderNotes(b);
            b.AddColumn<int>("extra", "order_notes", "integer", nullable: false, computedColumnSql: "order_id * 2", stored: true);
        }),
        Operation("mc0013-inline", "Create a table with a stored generated column", b => b.CreateTable("order_notes", t => new
        {
            id = t.Column<int>("integer", nullable: false),
            extra = t.Column<int>("integer", nullable: false, computedColumnSql: "id * 2", stored: true),
        })),
        Avoids("mc0013-advice-virtual", "Add a virtual generated column", "Use a virtual generated column",
            b => b.Sql("ALTER TABLE orders ADD COLUMN extra integer GENERATED ALWAYS AS (quantity * 2) VIRTUAL"))
            with { MinServerMajor = 18 },
        Avoids("mc0013-advice-plain", "Add a plain column and backfill it", "add a plain column and backfill",
            b => b.AddColumn<int>("extra", "orders", "integer", nullable: true)),

        // MC0014
        Operation("mc0014-identity", "Add an identity column", b => AddIdentity(b, "orders")),
        Operation("mc0014-new-table", "Add an identity column to a table from the same migration", b =>
        {
            CreateOrderNotes(b);
            AddIdentity(b, "order_notes");
        }),
        Operation("mc0014-inline", "Create a table with an identity column", b => b.CreateTable("order_notes", t => new
        {
            id = t.Column<int>("integer", nullable: false)
                .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
        })),
        Avoids("mc0014-advice-sequence", "Add a nullable column, attach a sequence, then backfill",
            "attach a sequence with SET DEFAULT nextval('...') and backfill", b =>
            {
                b.AddColumn<int>("extra", "orders", "integer", nullable: true);
                b.Sql("CREATE SEQUENCE orders_extra_seq OWNED BY orders.extra");
                b.Sql("ALTER TABLE orders ALTER COLUMN extra SET DEFAULT nextval('orders_extra_seq')");
            }),
        new LabCase("mc0014-advice-identity", "Add a nullable column with a sequence, backfill it, then make it NOT NULL and an identity", CaseRole.Advice,
        [
            new(b =>
            {
                b.AddColumn<int>("extra", "orders", "integer", nullable: true);
                b.Sql("CREATE SEQUENCE orders_extra_seq");
                b.Sql("ALTER TABLE orders ALTER COLUMN extra SET DEFAULT nextval('orders_extra_seq')");
            }),
            Backfill,
            .. MakeNotNull("extra"),
            new(b =>
            {
                b.Sql("ALTER TABLE orders ALTER COLUMN extra DROP DEFAULT, "
                    + "ALTER COLUMN extra ADD GENERATED BY DEFAULT AS IDENTITY (START WITH 1000000)");
                b.Sql("DROP SEQUENCE orders_extra_seq");
            }),
        ])
        {
            Advice = AdviceKind.Avoids,
            AdviceQuote = "then replace the default with ADD GENERATED BY DEFAULT AS IDENTITY",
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
        Avoids("mc0015-advice-using-index", "Build the index concurrently, then attach it",
            "CREATE UNIQUE INDEX CONCURRENTLY", b =>
            {
                b.Sql("CREATE UNIQUE INDEX CONCURRENTLY uq_orders_code ON orders (code)", suppressTransaction: true);
                b.Sql("ALTER TABLE orders ADD CONSTRAINT uq_orders_code UNIQUE USING INDEX uq_orders_code");
            }),

        // MC0018
        Operation("mc0018-drop-index", "Drop an index", b => b.DropIndex("ix_orders_quantity", "orders")),
        Operation("mc0018-drop-index-concurrently", "Drop an index configured with `IsCreatedConcurrently()`",
            b => b.DropIndex("ix_orders_quantity", "orders").Annotation("Npgsql:CreatedConcurrently", true)),
        Operation("mc0018-new-table", "Drop an index of a table from the same migration", b =>
        {
            CreateOrderNotes(b);
            b.CreateIndex("ix_order_notes_body", "order_notes", "body");
            b.DropIndex("ix_order_notes_body", "order_notes");
        }),
        Avoids("mc0018-advice-concurrently", "`DROP INDEX CONCURRENTLY` as raw SQL", "DROP INDEX CONCURRENTLY",
            b => b.Sql("DROP INDEX CONCURRENTLY ix_orders_quantity", suppressTransaction: true)),
    ];

    private const string ForeignKeyNotValid =
        "ALTER TABLE orders ADD CONSTRAINT fk_orders_customers FOREIGN KEY (customer_id) REFERENCES customers (id) NOT VALID";

    private const string CheckNotValid =
        "ALTER TABLE orders ADD CONSTRAINT ck_orders_quantity CHECK (quantity >= 0) NOT VALID";

    // A property: All is initialized before a field declared here would be.
    private static LabVariant[] TimeZones =>
    [
        new("TimeZone=UTC", "SET TIME ZONE 'UTC'"),
        new("TimeZone=Europe/Warsaw", "SET TIME ZONE 'Europe/Warsaw'"),
    ];

    private static LabCase ChangeType<TOld, TNew>(string slug, string column, string oldType, string newType) =>
        Operation($"mc0005-{slug}", $"Change `{oldType}` to `{newType}`", b => b.AlterColumn<TNew>(
            column, "orders", newType, nullable: false, oldClrType: typeof(TOld), oldType: oldType));

    private static LabCase AddWithDefault(string slug, string type, string sql) =>
        Operation($"mc0011-{slug}", $"Add a NOT NULL column with `{sql}`", b => b.AddColumn<object>(
            "extra", "orders", type, nullable: false, defaultValueSql: sql));

    private static void AddIdentity(MigrationBuilder b, string table) =>
        b.AddColumn<int>("extra", table, "integer", nullable: false)
            .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn);

    private static void CreateOrderNotes(
        MigrationBuilder b,
        Action<CreateTableBuilder<OrderNotes>>? constraints = null) =>
        b.CreateTable(
            "order_notes",
            t => new OrderNotes(
                t.Column<int>("integer", nullable: false),
                t.Column<int>("integer", nullable: false),
                t.Column<string>("text", nullable: true)),
            constraints: constraints);
}
