using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace MigrationGuard.FixturesHistory;

/// <summary>
/// Two branches made the same column required, so the last migration repeats what the second one did. Written by hand,
/// with a store type that PostgreSQL, SQL Server and MySQL share.
/// </summary>
public class MergedBranchContext : DbContext;

[DbContext(typeof(MergedBranchContext)), Migration("20260101000000_MergedCreate")]
public class MergedCreate : CreateMembers;

[DbContext(typeof(MergedBranchContext)), Migration("20260102000000_MergedRequireEmail")]
public class MergedRequireEmail : RequireMemberEmail;

[DbContext(typeof(MergedBranchContext)), Migration("20260103000000_MergedAddAge")]
public class MergedAddAge : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.AddColumn<int>("Age", "Members", "int", nullable: true);
}

[DbContext(typeof(MergedBranchContext)), Migration("20260104000000_MergedRequireEmailAgain")]
public class MergedRequireEmailAgain : RequireMemberEmail;

/// <summary>The same history with a migration that cannot be read before the last one.</summary>
public class UnreadableHistoryContext : DbContext;

[DbContext(typeof(UnreadableHistoryContext)), Migration("20260101000000_UnreadableCreate")]
public class UnreadableCreate : CreateMembers;

[DbContext(typeof(UnreadableHistoryContext)), Migration("20260102000000_UnreadableRequireEmail")]
public class UnreadableRequireEmail : RequireMemberEmail;

[DbContext(typeof(UnreadableHistoryContext)), Migration("20260103000000_UnreadableScript")]
public class UnreadableScript : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) =>
        throw new FileNotFoundException("The script of the migration is not next to the application.");
}

[DbContext(typeof(UnreadableHistoryContext)), Migration("20260104000000_UnreadableRequireEmailAgain")]
public class UnreadableRequireEmailAgain : RequireMemberEmail;

public abstract class CreateMembers : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.CreateTable(
            "Members",
            table => new { Id = table.Column<int>("int", nullable: false), Email = table.Column<string>("varchar(100)", nullable: true) },
            constraints: table => table.PrimaryKey("PK_Members", x => x.Id));

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.DropTable("Members");
}

public abstract class RequireMemberEmail : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.AlterColumn<string>(
            "Email", "Members", "varchar(100)", nullable: false, oldClrType: typeof(string), oldType: "varchar(100)", oldNullable: true);

    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.AlterColumn<string>(
            "Email", "Members", "varchar(100)", nullable: true, oldClrType: typeof(string), oldType: "varchar(100)");
}
