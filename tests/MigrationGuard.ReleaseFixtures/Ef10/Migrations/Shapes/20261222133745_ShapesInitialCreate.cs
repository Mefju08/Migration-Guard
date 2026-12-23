using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace MigrationGuard.ReleaseFixtures.Migrations.Shapes
{
    /// <inheritdoc />
    public partial class ShapesInitialCreate : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "app");

            migrationBuilder.EnsureSchema(
                name: "other");

            migrationBuilder.CreateTable(
                name: "Animal",
                schema: "app",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    Name = table.Column<string>(type: "text", nullable: false),
                    Discriminator = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: false),
                    cat_lives = table.Column<int>(type: "integer", nullable: true),
                    Shelter_City = table.Column<string>(type: "text", nullable: true),
                    Shelter_Street = table.Column<string>(type: "text", nullable: true),
                    chip_json = table.Column<string>(type: "jsonb", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Animal", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "CardPayments",
                schema: "app",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Total = table.Column<decimal>(type: "numeric", nullable: false),
                    Network = table.Column<string>(type: "text", nullable: false),
                    Billing_City = table.Column<string>(type: "text", nullable: true),
                    Billing_Street = table.Column<string>(type: "text", nullable: false),
                    terms_json = table.Column<string>(type: "jsonb", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CardPayments", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "CashPayments",
                schema: "app",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Total = table.Column<decimal>(type: "numeric", nullable: false),
                    Desk = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CashPayments", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Hobbies",
                schema: "other",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    Equipment = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Hobbies", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Parcels",
                schema: "app",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    Discriminator = table.Column<string>(type: "character varying(13)", maxLength: 13, nullable: false),
                    ReturnTo_City = table.Column<string>(type: "text", nullable: true),
                    ReturnTo_Street = table.Column<string>(type: "text", nullable: true),
                    contents_json = table.Column<string>(type: "jsonb", nullable: false),
                    Customs = table.Column<string>(type: "jsonb", nullable: true),
                    handling_json = table.Column<string>(type: "jsonb", nullable: true),
                    stops_json = table.Column<string>(type: "jsonb", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Parcels", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "People",
                schema: "app",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    full_name = table.Column<string>(type: "text", nullable: false),
                    Aliases = table.Column<List<string>>(type: "text[]", nullable: false),
                    Home_Street = table.Column<string>(type: "text", nullable: false),
                    Home_City = table.Column<string>(type: "text", nullable: true),
                    shadow_col = table.Column<string>(type: "text", nullable: true),
                    Work_City = table.Column<string>(type: "text", nullable: true),
                    Work_Street = table.Column<string>(type: "text", nullable: false),
                    Extra = table.Column<string>(type: "jsonb", nullable: true),
                    metadata_json = table.Column<string>(type: "jsonb", nullable: false),
                    tags_json = table.Column<string>(type: "jsonb", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_People", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Vehicle",
                schema: "app",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    Wheels = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Vehicle", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Biographies",
                schema: "app",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false),
                    Biography = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Biographies", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Biographies_People_Id",
                        column: x => x.Id,
                        principalSchema: "app",
                        principalTable: "People",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "Trucks",
                schema: "app",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false),
                    Load = table.Column<int>(type: "integer", nullable: false),
                    Garage_City = table.Column<string>(type: "text", nullable: true),
                    Garage_Street = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Trucks", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Trucks_Vehicle_Id",
                        column: x => x.Id,
                        principalSchema: "app",
                        principalTable: "Vehicle",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "HobbyPerson",
                schema: "app",
                columns: table => new
                {
                    HobbiesId = table.Column<int>(type: "integer", nullable: false),
                    PeopleId = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_HobbyPerson", x => new { x.HobbiesId, x.PeopleId });
                    table.ForeignKey(
                        name: "FK_HobbyPerson_Biographies_PeopleId",
                        column: x => x.PeopleId,
                        principalSchema: "app",
                        principalTable: "Biographies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_HobbyPerson_Hobbies_HobbiesId",
                        column: x => x.HobbiesId,
                        principalSchema: "other",
                        principalTable: "Hobbies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_HobbyPerson_PeopleId",
                schema: "app",
                table: "HobbyPerson",
                column: "PeopleId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "Animal",
                schema: "app");

            migrationBuilder.DropTable(
                name: "CardPayments",
                schema: "app");

            migrationBuilder.DropTable(
                name: "CashPayments",
                schema: "app");

            migrationBuilder.DropTable(
                name: "HobbyPerson",
                schema: "app");

            migrationBuilder.DropTable(
                name: "Parcels",
                schema: "app");

            migrationBuilder.DropTable(
                name: "Trucks",
                schema: "app");

            migrationBuilder.DropTable(
                name: "Biographies",
                schema: "app");

            migrationBuilder.DropTable(
                name: "Hobbies",
                schema: "other");

            migrationBuilder.DropTable(
                name: "Vehicle",
                schema: "app");

            migrationBuilder.DropTable(
                name: "People",
                schema: "app");
        }
    }
}
