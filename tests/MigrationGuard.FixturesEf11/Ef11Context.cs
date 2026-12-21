using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace MigrationGuard.FixturesEf11;

public class Widget
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
}

/// <summary>
/// A real EF Core 11 context whose migrations are generated with the EF 11 toolchain. Exists so the
/// Tool (built against EF 8) and the in-process Testing package are exercised against an EF Core 11
/// target on .NET 11 (ADR-002 § ALC vs EF Core 11 and runtime selection).
/// </summary>
public class Ef11Context : DbContext
{
    public DbSet<Widget> Widgets => Set<Widget>();

    protected override void OnConfiguring(DbContextOptionsBuilder options) =>
        options.UseNpgsql("Host=localhost;Database=migrationguard_ef11;Username=fixtures;Password=fixtures");

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Widget>().HasIndex(w => w.Name);

        // An IsCreatedConcurrently() index on (Id, Name) was added and removed again: Npgsql 11 generates
        // DROP INDEX CONCURRENTLY for that removal, which MC0018 must not flag.
    }
}

public class Ef11ContextFactory : IDesignTimeDbContextFactory<Ef11Context>
{
    public Ef11Context CreateDbContext(string[] args) => new();
}
