using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MigrationGuard.Fixtures.Migrations.MySql
{
    /// <inheritdoc />
    public partial class MyAddWidgetQuantityCheck : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddCheckConstraint(
                name: "CK_Widget_Quantity",
                table: "Widgets",
                sql: "`Quantity` >= 0");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_Widget_Quantity",
                table: "Widgets");
        }
    }
}
