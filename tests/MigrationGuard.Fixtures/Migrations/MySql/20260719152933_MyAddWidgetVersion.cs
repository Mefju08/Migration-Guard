using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MigrationGuard.Fixtures.Migrations.MySql
{
    /// <inheritdoc />
    public partial class MyAddWidgetVersion : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "Version",
                table: "Widgets",
                type: "int",
                nullable: false,
                defaultValue: 1);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Version",
                table: "Widgets");
        }
    }
}
