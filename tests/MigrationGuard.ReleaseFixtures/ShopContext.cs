using Microsoft.EntityFrameworkCore;

namespace MigrationGuard.ReleaseFixtures;

public class Customer
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
}

public class Order
{
    public int Id { get; set; }
    public int CustomerId { get; set; }
    public Customer? Customer { get; set; }
    public decimal Amount { get; set; }
}

/// <summary>
/// The model after a whole expand/contract: <c>Customer.Bio</c> left the model in StopUsingBio and the database in
/// DropBio. The later migrations drop <c>Customer.Notes</c> and the entity LegacyAudit in one step and rename
/// <c>Order.Total</c>.
/// </summary>
public class ShopContext : DbContext
{
    public DbSet<Customer> Customers => Set<Customer>();
    public DbSet<Order> Orders => Set<Order>();

    protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder) => optionsBuilder.UseNpgsql("Host=localhost");
}
