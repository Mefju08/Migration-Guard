using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MigrationGuard.FixturesPomelo.Migrations
{
    /// <inheritdoc />
    public partial class AddComputedAndAutoIncrement : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Added by hand: a migration can ask which provider it runs with.
            if (ActiveProvider == "Pomelo.EntityFrameworkCore.MySql")
                migrationBuilder.DropTable(name: "GadgetBackups");

            migrationBuilder.AddColumn<int>(
                name: "Sequence",
                table: "Gadgets",
                type: "int",
                nullable: false,
                defaultValue: 0)
                .Annotation("MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.IdentityColumn);

            migrationBuilder.AddColumn<int>(
                name: "Doubled",
                table: "Gadgets",
                type: "int",
                nullable: false,
                computedColumnSql: "Quantity * 2",
                stored: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Doubled",
                table: "Gadgets");

            migrationBuilder.DropColumn(
                name: "Sequence",
                table: "Gadgets");
        }
    }
}
