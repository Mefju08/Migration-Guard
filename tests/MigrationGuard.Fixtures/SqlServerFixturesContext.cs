using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace MigrationGuard.Fixtures;

public class Product
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string Code { get; set; } = "";
    public long Amount { get; set; }
    public int Version { get; set; }
    public int? CategoryId { get; set; }
    public Category? Category { get; set; }
}

public class Category
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
}

/// <summary>
/// A second real context, on SQL Server, so the SqlServerProfile gets end-to-end coverage — in
/// particular the deliberate differences from PostgreSQL: index creation is Warning (not Error),
/// the PostgreSQL-specific rules (MC0004/MC0005/MC0006) stay silent, and MC0011 stays conservative
/// even for a constant default. Design-time connection string only; no database is contacted.
/// </summary>
public class SqlServerFixturesContext : DbContext
{
    public DbSet<Product> Products => Set<Product>();
    public DbSet<Category> Categories => Set<Category>();

    protected override void OnConfiguring(DbContextOptionsBuilder options) =>
        options.UseSqlServer("Server=localhost;Database=migrationguard_fixtures;Trusted_Connection=True;TrustServerCertificate=True");

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Product>().Property(p => p.Name).HasMaxLength(200);
        modelBuilder.Entity<Product>().Property(p => p.Code).HasMaxLength(50);
        modelBuilder.Entity<Product>().HasIndex(p => p.Name);

        // Built WITH (ONLINE = ON) by the provider, so MC0003 stays silent.
        modelBuilder.Entity<Product>().HasIndex(p => p.Code).IsCreatedOnline();

        // A constant (non-volatile) default: metadata-only on PostgreSQL 11+, but SQL Server's
        // behavior is edition-dependent and unverified, so MC0011 stays conservative here (MC0011 doc).
        modelBuilder.Entity<Product>().Property(p => p.Version).HasDefaultValue(1);
    }
}

public class SqlServerFixturesContextFactory : IDesignTimeDbContextFactory<SqlServerFixturesContext>
{
    public SqlServerFixturesContext CreateDbContext(string[] args) => new();
}
