using Microsoft.EntityFrameworkCore;

namespace MigrationGuard.ReleaseFixtures;

public class Member
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
}

/// <summary>
/// Three required columns left the model and stayed in the database: Bio as it was, Motto made nullable, and Phone, which has
/// a default since AddPhone. The new version cannot insert rows because of Bio, and the old one cannot read those rows because
/// of Motto.
/// </summary>
public class ExpandContext : DbContext
{
    public DbSet<Member> Members => Set<Member>();

    protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder) => optionsBuilder.UseNpgsql("Host=localhost");
}
