using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace MigrationGuard.Fixtures;

/// <summary>
/// Migrations as EF Core 1 and 2 wrote them: the operations name no store type, only the model next to them does.
/// Written by hand, because <c>migrations add</c> of a supported version always names the type.
/// </summary>
public class UntypedFixturesContext : DbContext
{
    protected override void OnConfiguring(DbContextOptionsBuilder options) =>
        options.UseSqlServer("Server=localhost;Database=migrationguard_untyped;Trusted_Connection=True;TrustServerCertificate=True");
}

[DbContext(typeof(UntypedFixturesContext))]
[Migration("20180101000000_UntypedInitialCreate")]
public class UntypedInitialCreate : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.CreateTable(
            "Readings",
            table => new { Id = table.Column<int>(nullable: false), Unit = table.Column<string>(nullable: true) },
            constraints: table => table.PrimaryKey("PK_Readings", x => x.Id));

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.DropTable("Readings");

    protected override void BuildTargetModel(ModelBuilder modelBuilder) => modelBuilder.Entity("Reading", b =>
    {
        b.Property<int>("Id").HasColumnType("int");
        b.Property<string>("Unit").HasColumnType("varchar(20)");
        b.HasKey("Id");
        b.ToTable("Readings");
    });
}

[DbContext(typeof(UntypedFixturesContext))]
[Migration("20180102000000_UntypedChangeUnit")]
public class UntypedChangeUnit : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.AlterColumn<string>(name: "Unit", table: "Readings", nullable: true, oldClrType: typeof(string));

    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.AlterColumn<string>(name: "Unit", table: "Readings", nullable: true, oldClrType: typeof(string));

    protected override void BuildTargetModel(ModelBuilder modelBuilder) => modelBuilder.Entity("Reading", b =>
    {
        b.Property<int>("Id").HasColumnType("int");
        b.Property<string>("Unit").HasColumnType("nvarchar(20)");
        b.HasKey("Id");
        b.ToTable("Readings");
    });
}
