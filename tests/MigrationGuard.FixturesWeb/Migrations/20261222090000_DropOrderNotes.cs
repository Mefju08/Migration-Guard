using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace MigrationGuard.FixturesWeb.Migrations;

[DbContext(typeof(WebContext))]
[Migration("20261222090000_DropOrderNotes")]
public class DropOrderNotes : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.DropColumn(name: "Notes", table: "Orders");

    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.AddColumn<string>(name: "Notes", table: "Orders", type: "text", nullable: true);
}
