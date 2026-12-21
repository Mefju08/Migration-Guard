using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MigrationGuard.FixturesEf11.Migrations;

/// <inheritdoc />
public partial class _20261221224129_Ef11CreateWidgetIdNameIndexConcurrently : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateIndex(
            name: "IX_Widgets_Id_Name",
            table: "Widgets",
            columns: new[] { "Id", "Name" })
            .Annotation("Npgsql:CreatedConcurrently", true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_Widgets_Id_Name",
            table: "Widgets")
            .Annotation("Npgsql:CreatedConcurrently", true);
    }
}
