using Microsoft.EntityFrameworkCore;

namespace MigrationGuard.ReleaseFixtures;

public class Contact
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
}

public class Visit
{
    public int Id { get; set; }
    public DateTime Date { get; set; }
    public string? Remarks { get; set; }
}

/// <summary>
/// Two branches added a migration each (AddPhone, AddRemarks) and were merged, so the model of the later one does not
/// have the column of the other. The empty migration Realign brings model and snapshot together again, and DropPhone drops
/// the column of the other branch. DropImports was written by hand: no model has ever had its table.
/// </summary>
public class ParallelContext : DbContext
{
    public DbSet<Contact> Contacts => Set<Contact>();
    public DbSet<Visit> Visits => Set<Visit>();

    protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder) => optionsBuilder.UseNpgsql("Host=localhost");
}
