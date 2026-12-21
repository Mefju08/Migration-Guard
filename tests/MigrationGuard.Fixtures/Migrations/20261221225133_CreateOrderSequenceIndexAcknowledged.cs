using Microsoft.EntityFrameworkCore.Migrations;
using MigrationGuard.Annotations;

#nullable disable

namespace MigrationGuard.Fixtures.Migrations
{
    // Attribute added by hand: an acknowledged finding for the code scanning workflow.
    /// <inheritdoc />
    [SafeToRun("MC0003", "Orders is small in this fixture; a blocking index build is acceptable here.")]
    public partial class CreateOrderSequenceIndexAcknowledged : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "IX_Orders_Sequence",
                table: "Orders",
                column: "Sequence");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Orders_Sequence",
                table: "Orders");
        }
    }
}
