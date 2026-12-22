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
    public Guid PublicId { get; set; }
    public decimal TotalWithTax { get; set; }
    public int Sequence { get; set; }
    public string Code { get; set; } = "";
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

        // Built with CREATE INDEX CONCURRENTLY by Npgsql, so MC0003 stays silent.
        modelBuilder.Entity<Customer>().HasIndex(c => c.Name).IsCreatedConcurrently();

        // Two plain index builds: one is reported, the other carries [SafeToRun] with a reason. The code
        // scanning workflow uploads both, so a pull request shows how each of them is treated.
        modelBuilder.Entity<Order>().HasIndex(o => o.Remarks);
        modelBuilder.Entity<Order>().HasIndex(o => o.Sequence);

        modelBuilder.Entity<Customer>()
            .HasOne(c => c.ReferredBy)
            .WithMany()
            .HasForeignKey(c => c.ReferredById);

        // PostgreSQL 11+ evaluates now() once and does not rewrite the table (MC0011 stays silent), but it computes
        // a volatile default for every row (MC0011).
        modelBuilder.Entity<Order>().Property(o => o.CreatedAt).HasDefaultValueSql("now()");
        modelBuilder.Entity<Order>().Property(o => o.PublicId).HasDefaultValueSql("gen_random_uuid()");

        modelBuilder.Entity<Order>().ToTable(t =>
            t.HasCheckConstraint("CK_Orders_Quantity_Positive", "\"Quantity\" >= 0"));

        // Stored generated column: PostgreSQL rewrites the whole table (MC0013).
        modelBuilder.Entity<Order>().Property(o => o.TotalWithTax)
            .HasComputedColumnSql("\"Total\" * 1.23", stored: true);

        // Identity column added to an existing table: also a rewrite (MC0014).
        modelBuilder.Entity<Order>().Property(o => o.Sequence).UseIdentityByDefaultColumn();

        // Unique constraint on an existing table: ACCESS EXCLUSIVE on PostgreSQL (MC0015).
        modelBuilder.Entity<Order>().Property(o => o.Code).HasDefaultValue("");
        modelBuilder.Entity<Order>().HasAlternateKey(o => o.Code);

        // The json column from AddOrderPayloadJson (MC0016) was later dropped by DropOrderPayloadBlankReason.
        // The four-column index from CreateWideOrderIndex (MC0017) was later removed from the model:
        // the DropWideOrderIndex migration exercises MC0018 (DROP INDEX under ACCESS EXCLUSIVE).
    }
}

/// <summary>
/// A context that owns no migrations — exercises the CLI's zero-migrations guard: pointing the tool at
/// an assembly whose migrations belong to a different context must fail loudly, not report "clean".
/// </summary>
public class NoMigrationsContext : DbContext
{
    public DbSet<Customer> Customers => Set<Customer>();

    protected override void OnConfiguring(DbContextOptionsBuilder options) =>
        options.UseNpgsql("Host=localhost;Database=migrationguard_nomigrations;Username=fixtures;Password=fixtures");
}

public class FixturesContextFactory : IDesignTimeDbContextFactory<FixturesContext>
{
    public FixturesContext CreateDbContext(string[] args) => new();
}
