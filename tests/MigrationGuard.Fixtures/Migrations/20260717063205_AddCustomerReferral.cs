using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MigrationGuard.Fixtures.Migrations
{
    /// <inheritdoc />
    public partial class AddCustomerReferral : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "ReferredById",
                table: "Customers",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Customers_ReferredById",
                table: "Customers",
                column: "ReferredById");

            migrationBuilder.AddForeignKey(
                name: "FK_Customers_Customers_ReferredById",
                table: "Customers",
                column: "ReferredById",
                principalTable: "Customers",
                principalColumn: "Id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Customers_Customers_ReferredById",
                table: "Customers");

            migrationBuilder.DropIndex(
                name: "IX_Customers_ReferredById",
                table: "Customers");

            migrationBuilder.DropColumn(
                name: "ReferredById",
                table: "Customers");
        }
    }
}
