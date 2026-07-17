using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MigrationGuard.Fixtures.Migrations
{
    /// <inheritdoc />
    public partial class AddOrderTotalWithTax : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "TotalWithTax",
                table: "Orders",
                type: "numeric",
                nullable: false,
                computedColumnSql: "\"Total\" * 1.23",
                stored: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "TotalWithTax",
                table: "Orders");
        }
    }
}
