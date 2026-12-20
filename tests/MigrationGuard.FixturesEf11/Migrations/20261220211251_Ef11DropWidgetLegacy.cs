using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MigrationGuard.FixturesEf11.Migrations;

/// <inheritdoc />
public partial class _20261220211251_Ef11DropWidgetLegacy : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "Legacy",
            table: "Widgets");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "Legacy",
            table: "Widgets",
            type: "text",
            nullable: true);
    }
}
