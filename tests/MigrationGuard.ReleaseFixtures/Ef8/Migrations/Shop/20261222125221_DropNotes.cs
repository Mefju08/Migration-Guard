using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MigrationGuard.ReleaseFixtures.Migrations.Shop
{
    /// <inheritdoc />
    public partial class DropNotes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Notes",
                table: "Customers");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Notes",
                table: "Customers",
                type: "text",
                nullable: true);
        }
    }
}
