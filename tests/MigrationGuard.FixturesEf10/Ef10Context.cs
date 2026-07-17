using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace MigrationGuard.FixturesEf10;

public class Widget
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
}

/// <summary>
/// A real EF Core 10 context whose migrations are generated with the EF 10 toolchain. Exists solely so
/// the Tool's isolated AssemblyLoadContext (built against EF 8) is exercised against a target TWO
/// majors newer — the direction ADR-002 could not verify from the EF 8/9 spike alone.
/// </summary>
public class Ef10Context : DbContext
{
    public DbSet<Widget> Widgets => Set<Widget>();

    protected override void OnConfiguring(DbContextOptionsBuilder options) =>
        options.UseNpgsql("Host=localhost;Database=migrationguard_ef10;Username=fixtures;Password=fixtures");

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Widget>().HasIndex(w => w.Name);
    }
}

public class Ef10ContextFactory : IDesignTimeDbContextFactory<Ef10Context>
{
    public Ef10Context CreateDbContext(string[] args) => new();
}
