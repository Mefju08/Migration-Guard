using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace MigrationGuard.Core.Tests;

public class MigrationLoaderTests
{
    private const string Npgsql = "Npgsql.EntityFrameworkCore.PostgreSQL";

    private sealed class NoDown : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.DropColumn("c", "t");
    }

    private sealed class DownNotImplemented : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.DropColumn("c", "t");

        protected override void Down(MigrationBuilder migrationBuilder) => throw new NotImplementedException();
    }

    private sealed class DownFails : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.DropColumn("c", "t");

        protected override void Down(MigrationBuilder migrationBuilder) => throw new InvalidOperationException("down");
    }

    private sealed class UpNotSupported : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder) => throw new NotSupportedException("up");
    }

    [Theory]
    [InlineData(typeof(NoDown))]
    [InlineData(typeof(DownNotImplemented))]
    public void Read_IrreversibleMigration_HasNoDownOperationsAndKeepsUp(Type migrationType)
    {
        MigrationInfo migration = MigrationLoader.Read(migrationType, Npgsql);

        Assert.IsType<DropColumnOperation>(Assert.Single(migration.UpOperations));
        Assert.Empty(migration.DownOperations);
    }

    [Fact]
    public void Read_DownThrowingAnythingElse_IsNotSwallowed()
    {
        // Only the two "this migration is not reversible" exceptions are an answer; any other failure means
        // the migration could not be read, which must never look like a clean result (ADR-002).
        InvalidOperationException ex = Assert.Throws<InvalidOperationException>(
            () => MigrationLoader.Read(typeof(DownFails), Npgsql));

        Assert.Equal("down", ex.Message);
    }

    [Fact]
    public void Read_UpThrowingNotSupported_IsNotSwallowed()
    {
        NotSupportedException ex = Assert.Throws<NotSupportedException>(
            () => MigrationLoader.Read(typeof(UpNotSupported), Npgsql));

        Assert.Equal("up", ex.Message);
    }
}
