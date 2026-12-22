using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace MigrationGuard.LockLab;

public static class SqlServerScenarios
{
    public static IReadOnlyList<Scenario> All { get; } =
    [
        new(TransactionRun.NextMigration, typeof(SqlServerNextMigrationContext)),
        new(TransactionRun.SuppressTransaction, typeof(SqlServerSuppressTransactionContext)),
        new(TransactionRun.Boundaries, typeof(SqlServerBoundariesContext)),
    ];
}

/// <summary>An online index in a migration of its own, after one that changes the same table.</summary>
public sealed class SqlServerNextMigrationContext(DbContextOptions options) : ScenarioContext(options);

[DbContext(typeof(SqlServerNextMigrationContext)), Migration("1_AddColumn")]
public sealed class SqlServerNextMigrationAdd() : SqlServerAddColumn("first");

[DbContext(typeof(SqlServerNextMigrationContext)), Migration("2_CreateIndexOnline")]
public sealed class SqlServerNextMigrationIndex : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.CreateIndex("ix_orders_note", "orders", "note").Annotation("SqlServer:Online", true);
}

[DbContext(typeof(SqlServerNextMigrationContext)), Migration("3_AddColumn")]
public sealed class SqlServerNextMigrationAddAgain() : SqlServerAddColumn("second");

/// <summary>The same index as raw SQL with <c>suppressTransaction: true</c>.</summary>
public sealed class SqlServerSuppressTransactionContext(DbContextOptions options) : ScenarioContext(options);

[DbContext(typeof(SqlServerSuppressTransactionContext)), Migration("1_AddColumn")]
public sealed class SqlServerSuppressTransactionAdd() : SqlServerAddColumn("first");

[DbContext(typeof(SqlServerSuppressTransactionContext)), Migration("2_CreateIndexOnline")]
public sealed class SqlServerSuppressTransactionIndex : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql("CREATE INDEX ix_orders_note ON orders (note) WITH (ONLINE = ON)", suppressTransaction: true);
}

[DbContext(typeof(SqlServerSuppressTransactionContext)), Migration("3_AddColumn")]
public sealed class SqlServerSuppressTransactionAddAgain() : SqlServerAddColumn("second");

/// <summary>What ends a transaction, the end of a migration and a statement with <c>suppressTransaction: true</c>, and what
/// does not: an index with <c>IsCreatedOnline()</c>.</summary>
public sealed class SqlServerBoundariesContext(DbContextOptions options) : ScenarioContext(options);

[DbContext(typeof(SqlServerBoundariesContext)), Migration("1_AddColumn")]
public sealed class SqlServerBoundariesAdd() : SqlServerAddColumn("position");

[DbContext(typeof(SqlServerBoundariesContext)), Migration("2_SuppressTransaction")]
public sealed class SqlServerSuppressTransactionInTheMiddle : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable("order_notes", t => new { id = t.Column<int>("int", nullable: false) });
        migrationBuilder.Sql("CREATE INDEX ix_orders_note ON orders (note) WITH (ONLINE = ON)", suppressTransaction: true);
        migrationBuilder.AddColumn<int>("first", "orders", "int", nullable: true);
    }
}

[DbContext(typeof(SqlServerBoundariesContext)), Migration("3_Backfill")]
public sealed class SqlServerBackfillPosition : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("UPDATE orders SET position = id");
}

[DbContext(typeof(SqlServerBoundariesContext)), Migration("4_CreateIndexOnline")]
public sealed class SqlServerIndexInTheMiddle : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<int>("second", "orders", "int", nullable: true);
        migrationBuilder.CreateIndex("ix_orders_position", "orders", "position").Annotation("SqlServer:Online", true);
        migrationBuilder.AddColumn<int>("third", "orders", "int", nullable: true);
    }
}

[DbContext(typeof(SqlServerBoundariesContext)), Migration("5_DropIndex")]
public sealed class SqlServerDropIndex : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex("ix_orders_position", "orders");
        migrationBuilder.AddColumn<int>("fourth", "orders", "int", nullable: true);
    }
}

public abstract class SqlServerAddColumn(string column) : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.AddColumn<int>(column, "orders", "int", nullable: true);
}
