using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace MigrationGuard.Fixtures;

public class Customer
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string Email { get; set; } = "";
    public string Phone { get; set; } = "";
    public int? ReferredById { get; set; }
    public Customer? ReferredBy { get; set; }
    public List<Order> Orders { get; set; } = new();
}

public class Order
{
    public int Id { get; set; }
    public decimal Total { get; set; }
    public string Remarks { get; set; } = "";
    public long Quantity { get; set; }
    public DateTime CreatedAt { get; set; }
    public string? Summary { get; set; }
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

        modelBuilder.Entity<Customer>()
            .HasOne(c => c.ReferredBy)
            .WithMany()
            .HasForeignKey(c => c.ReferredById);

        // A volatile default: NOT NULL + now() rewrites the table even on PostgreSQL 11+ (MC0011).
        modelBuilder.Entity<Order>().Property(o => o.CreatedAt).HasDefaultValueSql("now()");
    }
}

public class FixturesContextFactory : IDesignTimeDbContextFactory<FixturesContext>
{
    public FixturesContext CreateDbContext(string[] args) => new();
}
