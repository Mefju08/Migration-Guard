using Microsoft.EntityFrameworkCore.Migrations;
using MigrationGuard.Annotations;

#nullable disable

namespace MigrationGuard.Fixtures.Migrations
{
    /// <inheritdoc />
    [SafeToRun("MC0003", "Orders is small in this fixture; a blocking index build is acceptable here.")]
    public partial class CreateOrderTotalIndexSafe : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "IX_Orders_Total",
                table: "Orders",
                column: "Total");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Orders_Total",
                table: "Orders");
        }
    }
}
