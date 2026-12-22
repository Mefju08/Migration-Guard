using System.Reflection;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace MigrationGuard.Corpus.WebFixture;

public static class Program
{
    public static void Main(string[] args) => WebApplication.CreateBuilder(args).Build().Run();
}

/// <summary>This type cannot be loaded without the ASP.NET Core runtime.</summary>
public class HomeController : ControllerBase;

/// <summary>The tool brings an older version of the assembly of this interface.</summary>
public sealed class Scope : IServiceScope
{
    public IServiceProvider ServiceProvider => throw new NotSupportedException();

    public void Dispose()
    {
    }
}

public class WebContext(DbContextOptions<WebContext> options) : DbContext(options);

public class ExitContext(DbContextOptions<ExitContext> options) : DbContext(options);

public class SplitContext(DbContextOptions<SplitContext> options) : DbContext(options);

/// <summary>Another migration for the tool than for the runner of the corpus.</summary>
[DbContext(typeof(SplitContext))]
[Migration("20261222120000_LooksAtItsHost")]
public class LooksAtItsHost : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        if (Assembly.GetEntryAssembly()?.GetName().Name == "MigrationGuard.Tool")
            migrationBuilder.DropColumn("Legacy", "Orders");
        else
            migrationBuilder.AddColumn<int>("Count", "Orders", nullable: true);
    }
}

[DbContext(typeof(ExitContext))]
[Migration("20261222120000_Exits")]
public class Exits : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => Environment.Exit(0);
}

[DbContext(typeof(WebContext))]
[Migration("20261222120000_DropLegacy")]
public class DropLegacy : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.DropColumn("Legacy", "Orders");
}

/// <summary>For the projects of the corpus: a migration that fails, and one that prints and has raw SQL.</summary>
[DbContext(typeof(WebContext))]
[Migration("20261222120100_Fails")]
public class Fails : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => throw new InvalidOperationException("secret text");
}

[DbContext(typeof(WebContext))]
[Migration("20261222120150_FailsOddly")]
public class FailsOddly : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => throw new Błąd<int>();
}

public class Błąd<T> : Exception;

[DbContext(typeof(WebContext))]
[Migration("20261222120200_Prints")]
public class Prints : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        Console.WriteLine("{\"printed\": \"by a migration\"}");
        migrationBuilder.AddColumn<int>("Count", "Orders", nullable: false, defaultValueSql: "secret_function()");
        migrationBuilder.Sql("SELECT secret FROM table");
        migrationBuilder.Sql("SET lock_timeout = '5s'");
    }
}
