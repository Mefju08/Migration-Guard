using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MigrationGuard.ReleaseFixtures.Migrations.Parallel;

/// <inheritdoc />
public partial class _20261223062923_DropImports : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(name: "ImportedRows");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {

    }
}
