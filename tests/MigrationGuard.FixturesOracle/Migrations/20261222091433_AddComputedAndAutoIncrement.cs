using Microsoft.EntityFrameworkCore.Migrations;
using MySql.EntityFrameworkCore.Metadata;

#nullable disable

namespace MigrationGuard.FixturesOracle.Migrations
{
    /// <inheritdoc />
    public partial class AddComputedAndAutoIncrement : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Added by hand: a migration can ask which provider it runs with.
            if (ActiveProvider == "MySql.EntityFrameworkCore")
                migrationBuilder.DropTable(name: "GadgetBackups");

            migrationBuilder.AddColumn<int>(
                name: "Sequence",
                table: "Gadgets",
                type: "int",
                nullable: false,
                defaultValue: 0)
                .Annotation("MySQL:ValueGenerationStrategy", MySQLValueGenerationStrategy.IdentityColumn);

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
