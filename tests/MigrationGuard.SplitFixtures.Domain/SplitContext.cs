using Microsoft.EntityFrameworkCore;

namespace MigrationGuard.SplitFixtures.Domain;

public class Gadget
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
}

/// <summary>
/// A DbContext that lives in a different assembly than its migrations (declared here, migrated in
/// MigrationGuard.SplitFixtures.Migrations via MigrationsAssembly(...)). This is the layout the CLI's
/// referenced-assembly resolution has to handle — the context is not in the --assembly target.
/// </summary>
public class SplitContext : DbContext
{
    public SplitContext(DbContextOptions<SplitContext> options) : base(options) { }

    public DbSet<Gadget> Gadgets => Set<Gadget>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Gadget>().HasIndex(g => g.Name);
    }
}
