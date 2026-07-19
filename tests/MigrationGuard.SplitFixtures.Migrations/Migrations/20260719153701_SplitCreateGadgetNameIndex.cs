using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MigrationGuard.SplitFixtures.Migrations.Migrations
{
    /// <inheritdoc />
    public partial class SplitCreateGadgetNameIndex : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "IX_Gadgets_Name",
                table: "Gadgets",
                column: "Name");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Gadgets_Name",
                table: "Gadgets");
        }
    }
}
