using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MigrationGuard.Fixtures.Migrations.MySql
{
    /// <inheritdoc />
    public partial class MyAddWidgetCategory : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "CategoryId",
                table: "Widgets",
                type: "int",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "WidgetCategories",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.IdentityColumn),
                    Name = table.Column<string>(type: "longtext", nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_WidgetCategories", x => x.Id);
                })
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateIndex(
                name: "IX_Widgets_CategoryId",
                table: "Widgets",
                column: "CategoryId");

            migrationBuilder.AddForeignKey(
                name: "FK_Widgets_WidgetCategories_CategoryId",
                table: "Widgets",
                column: "CategoryId",
                principalTable: "WidgetCategories",
                principalColumn: "Id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Widgets_WidgetCategories_CategoryId",
                table: "Widgets");

            migrationBuilder.DropTable(
                name: "WidgetCategories");

            migrationBuilder.DropIndex(
                name: "IX_Widgets_CategoryId",
                table: "Widgets");

            migrationBuilder.DropColumn(
                name: "CategoryId",
                table: "Widgets");
        }
    }
}
