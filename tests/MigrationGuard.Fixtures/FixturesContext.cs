using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace MigrationGuard.Fixtures;

public class Customer
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string Email { get; set; } = "";
    public string? Phone { get; set; }
    public List<Order> Orders { get; set; } = new();
}

public class Order
{
    public int Id { get; set; }
    public decimal Total { get; set; }
    public string Remarks { get; set; } = "";
    public int CustomerId { get; set; }
    public Customer Customer { get; set; } = null!;
}

/// <summary>
/// A real EF Core context used to generate real migrations for the end-to-end tests. The connection
/// string is design-time only; no database is contacted for `migrations add` or for analysis.
/// </summary>
public class FixturesContext : DbContext
{
    public DbSet<Customer> Customers => Set<Customer>();
    public DbSet<Order> Orders => Set<Order>();

    protected override void OnConfiguring(DbContextOptionsBuilder options) =>
        options.UseNpgsql("Host=localhost;Database=migrationguard_fixtures;Username=fixtures;Password=fixtures");

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Customer>().HasIndex(c => c.Email);
        modelBuilder.Entity<Order>().HasIndex(o => o.Total);
    }
}

public class FixturesContextFactory : IDesignTimeDbContextFactory<FixturesContext>
{
    public FixturesContext CreateDbContext(string[] args) => new();
}
