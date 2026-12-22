using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace MigrationGuard.LockLab;

public static class PostgreSqlScenarios
{
    public static IReadOnlyList<Scenario> All { get; } =
    [
        new(TransactionRun.NextMigration, typeof(NextMigrationContext)),
        new(TransactionRun.SuppressTransaction, typeof(SuppressTransactionContext)),
        new(TransactionRun.Boundaries, typeof(BoundariesContext)),
    ];
}

/// <summary>The advice of MC0004, MC0006 and MC0012: validate in the migration after the one that adds the
/// constraint.</summary>
public sealed class NextMigrationContext(DbContextOptions options) : ScenarioContext(options);

[DbContext(typeof(NextMigrationContext)), Migration("1_AddConstraintsNotValid")]
public sealed class NextMigrationAdd : AddConstraintsNotValid;

[DbContext(typeof(NextMigrationContext)), Migration("2_ValidateConstraints")]
public sealed class NextMigrationValidate() : ValidateConstraints(suppressTransaction: false);

[DbContext(typeof(NextMigrationContext)), Migration("3_SetNotNull")]
public sealed class NextMigrationSetNotNull : SetNotNull;

/// <summary>The same with <c>suppressTransaction: true</c>, as the advice adds for EF Core 9.</summary>
public sealed class SuppressTransactionContext(DbContextOptions options) : ScenarioContext(options);

[DbContext(typeof(SuppressTransactionContext)), Migration("1_AddConstraintsNotValid")]
public sealed class SuppressTransactionAdd : AddConstraintsNotValid;

[DbContext(typeof(SuppressTransactionContext)), Migration("2_ValidateConstraints")]
public sealed class SuppressTransactionValidate() : ValidateConstraints(suppressTransaction: true);

[DbContext(typeof(SuppressTransactionContext)), Migration("3_SetNotNull")]
public sealed class SuppressTransactionSetNotNull : SetNotNull;

/// <summary>Everything that can end a transaction: the end of a migration, a statement with
/// <c>suppressTransaction: true</c>, and an index built or dropped concurrently.</summary>
public sealed class BoundariesContext(DbContextOptions options) : ScenarioContext(options);

[DbContext(typeof(BoundariesContext)), Migration("1_WidenColumn")]
public sealed class WidenColumn : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.AlterColumn<string>("note", "orders", "text", nullable: true, oldClrType: typeof(string), oldType: "varchar(50)", oldNullable: true);
}

[DbContext(typeof(BoundariesContext)), Migration("2_SuppressTransaction")]
public sealed class SuppressTransactionInTheMiddle : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable("order_notes", t => new { id = t.Column<int>("integer", nullable: false) });
        migrationBuilder.Sql("CREATE INDEX CONCURRENTLY ix_orders_note ON orders (note)", suppressTransaction: true);
        migrationBuilder.AddColumn<int>("position", "orders", "integer", nullable: true);
    }
}

[DbContext(typeof(BoundariesContext)), Migration("3_Backfill")]
public sealed class BackfillPosition : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("UPDATE orders SET position = id");
}

[DbContext(typeof(BoundariesContext)), Migration("4_CreateIndexConcurrently")]
public sealed class CreateIndexConcurrently : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<int>("first", "orders", "integer", nullable: true);
        migrationBuilder.CreateIndex("ix_orders_position", "orders", "position").Annotation("Npgsql:CreatedConcurrently", true);
        migrationBuilder.AddColumn<int>("second", "orders", "integer", nullable: true);
    }
}

[DbContext(typeof(BoundariesContext)), Migration("5_DropIndexConcurrently")]
public sealed class DropIndexConcurrently : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<int>("third", "orders", "integer", nullable: true);
        migrationBuilder.DropIndex("ix_orders_position", "orders").Annotation("Npgsql:CreatedConcurrently", true);
        migrationBuilder.AddColumn<int>("fourth", "orders", "integer", nullable: true);
    }
}

public abstract class AddConstraintsNotValid : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("ALTER TABLE orders ADD CONSTRAINT ck_orders_note CHECK (note IS NOT NULL) NOT VALID");
        migrationBuilder.Sql("ALTER TABLE orders ADD CONSTRAINT fk_orders_customers FOREIGN KEY (customer_id) REFERENCES customers (id) NOT VALID");
        migrationBuilder.Sql("ALTER TABLE orders ADD CONSTRAINT ck_orders_quantity CHECK (quantity >= 0) NOT VALID");
    }
}

public abstract class ValidateConstraints(bool suppressTransaction) : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("ALTER TABLE orders VALIDATE CONSTRAINT ck_orders_note", suppressTransaction);
        migrationBuilder.Sql("ALTER TABLE orders VALIDATE CONSTRAINT fk_orders_customers", suppressTransaction);
        migrationBuilder.Sql("ALTER TABLE orders VALIDATE CONSTRAINT ck_orders_quantity", suppressTransaction);
    }
}

public abstract class SetNotNull : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("ALTER TABLE orders ALTER COLUMN note SET NOT NULL");
        migrationBuilder.Sql("ALTER TABLE orders DROP CONSTRAINT ck_orders_note");
    }
}
