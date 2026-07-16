using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MigrationGuard.Fixtures.Migrations
{
    /// <inheritdoc />
    public partial class RenameOrderNotes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.RenameColumn(
                name: "Notes",
                table: "Orders",
                newName: "Remarks");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.RenameColumn(
                name: "Remarks",
                table: "Orders",
                newName: "Notes");
        }
    }
}
