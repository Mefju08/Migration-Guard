using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MigrationGuard.Fixtures.Migrations
{
    // Down removed by hand: a one-way migration, which EF Core reports by throwing from the base Down.
    /// <inheritdoc />
    public partial class DropOrderSummaryOneWay : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Summary",
                table: "Orders");
        }
    }
}
