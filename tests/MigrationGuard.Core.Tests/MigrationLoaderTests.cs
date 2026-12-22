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

    private sealed class DownThrows : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.DropColumn("c", "t");

        protected override void Down(MigrationBuilder migrationBuilder) => throw new Exception("Irreversible migration.");
    }

    private abstract class OneWayMigration : Migration
    {
        protected override void Down(MigrationBuilder migrationBuilder) => Refuse();

        private static void Refuse() => throw new InvalidOperationException("This migration cannot be reverted.");
    }

    private sealed class DownThrowsInItsBase : OneWayMigration
    {
        protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.DropColumn("c", "t");
    }

    private sealed class DownFails : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.DropColumn("c", "t");

        protected override void Down(MigrationBuilder migrationBuilder) =>
            migrationBuilder.Sql(File.ReadAllText($"{nameof(DownFails)}.missing.sql"));
    }

    private sealed class DownCannotLoad : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.DropColumn("c", "t");

        protected override void Down(MigrationBuilder migrationBuilder) =>
            throw new FileNotFoundException("Could not load file or assembly", "Contoso.Provider, Version=1.0.0.0");
    }

    private sealed class UpNotSupported : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder) => throw new NotSupportedException("up");
    }

    [Theory]
    [InlineData(typeof(NoDown))]
    [InlineData(typeof(DownNotImplemented))]
    [InlineData(typeof(DownThrows))]
    [InlineData(typeof(DownThrowsInItsBase))]
    public void Read_IrreversibleMigration_HasNoDownOperationsAndKeepsUp(Type migrationType)
    {
        MigrationInfo migration = MigrationLoader.Read(migrationType, Npgsql);

        Assert.IsType<DropColumnOperation>(Assert.Single(migration.UpOperations));
        Assert.Empty(migration.DownOperations);
    }

    [Theory]
    // Not the migration's own refusal: the file, or the assembly, is missing where the analysis runs. The migration
    // could not be read, which must never look like a clean result (ADR-002).
    [InlineData(typeof(DownFails))]
    [InlineData(typeof(DownCannotLoad))]
    public void Read_DownFailingForAnotherReason_IsNotSwallowed(Type migrationType) =>
        Assert.Throws<FileNotFoundException>(() => MigrationLoader.Read(migrationType, Npgsql));

    [Fact]
    public void Read_UpThrowingNotSupported_IsNotSwallowed()
    {
        NotSupportedException ex = Assert.Throws<NotSupportedException>(
            () => MigrationLoader.Read(typeof(UpNotSupported), Npgsql));

        Assert.Equal("up", ex.Message);
    }
}
