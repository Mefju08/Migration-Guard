using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MigrationGuard.Fixtures.Migrations
{
    /// <inheritdoc />
    public partial class AddOrderSummaryWithBackfill : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Summary",
                table: "Orders",
                type: "text",
                nullable: true);

            // Hand-written backfill, as a developer would add it: a data change in the same
            // transaction as the schema change, which Down then throws away.
            migrationBuilder.Sql(
                "UPDATE \"Orders\" SET \"Summary\" = \"Remarks\" || ' (' || \"Quantity\" || ')'");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Summary",
                table: "Orders");
        }
    }
}
