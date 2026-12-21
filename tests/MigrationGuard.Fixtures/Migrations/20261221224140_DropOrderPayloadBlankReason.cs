using Microsoft.EntityFrameworkCore.Migrations;
using MigrationGuard.Annotations;

#nullable disable

namespace MigrationGuard.Fixtures.Migrations
{
    // Attribute added by hand: without a reason it must not suppress anything.
    /// <inheritdoc />
    [SafeToRun("MC0001", "")]
    public partial class DropOrderPayloadBlankReason : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Payload",
                table: "Orders");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Payload",
                table: "Orders",
                type: "json",
                nullable: true);
        }
    }
}
