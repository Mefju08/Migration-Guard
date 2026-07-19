using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace MigrationGuard.Fixtures;

public class Widget
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string Code { get; set; } = "";
    public long Amount { get; set; }
    public string Label { get; set; } = "";
    public int Quantity { get; set; }
    public int? CategoryId { get; set; }
    public WidgetCategory? Category { get; set; }
    public decimal TotalWithTax { get; set; }
    public int Sequence { get; set; }
    public int Version { get; set; }
}

public class WidgetCategory
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
}

/// <summary>
/// A third real context, on MySQL (Pomelo), so the MySqlProfile gets end-to-end coverage — in
/// particular the deliberate differences from PostgreSQL: index create/drop is silent (online DDL),
/// a type change fires MC0005, adding a stored generated / auto-increment column fires MC0013/MC0014,
/// and adding a foreign key fires MC0006 (COPY). Entities are named Widget/WidgetCategory to keep the
/// migration id suffixes distinct from the other contexts. Design-time server version only; no
/// database is contacted.
/// </summary>
public class MySqlFixturesContext : DbContext
{
    public DbSet<Widget> Widgets => Set<Widget>();
    public DbSet<WidgetCategory> WidgetCategories => Set<WidgetCategory>();

    protected override void OnConfiguring(DbContextOptionsBuilder options) =>
        options.UseMySql(
            "Server=localhost;Database=migrationguard_fixtures;User=root;Password=root",
            new MySqlServerVersion(new Version(8, 0, 36)));

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Widget>().Property(w => w.Name).HasMaxLength(100);
        modelBuilder.Entity<Widget>().Property(w => w.Code).HasMaxLength(50);
        modelBuilder.Entity<Widget>().Property(w => w.Label).HasMaxLength(60);

        modelBuilder.Entity<Widget>().HasIndex(w => w.Name);

        modelBuilder.Entity<Widget>().Property(w => w.TotalWithTax)
            .HasComputedColumnSql("`Amount` * 1.23", stored: true);

        // UseMySqlIdentityColumn forces Pomelo to emit the MySql:ValueGenerationStrategy annotation on
        // the standalone AddColumn (a plain ValueGeneratedOnAdd on a non-key column does not), which is
        // what MC0014 keys off. AUTO_INCREMENT must be a key in a live database, but these migrations are
        // generated offline, so the fixture exercises the annotation path without needing one.
        modelBuilder.Entity<Widget>().Property(w => w.Sequence).UseMySqlIdentityColumn();

        modelBuilder.Entity<Widget>().ToTable(t =>
            t.HasCheckConstraint("CK_Widget_Quantity", "`Quantity` >= 0"));

        // A constant NOT NULL default. On MySQL 8 ADD COLUMN is instant/metadata-only, so MC0011 stays
        // silent even when Widgets is declared large — the deliberate contrast with SQL Server.
        modelBuilder.Entity<Widget>().Property(w => w.Version).HasDefaultValue(1);
    }
}

public class MySqlFixturesContextFactory : IDesignTimeDbContextFactory<MySqlFixturesContext>
{
    public MySqlFixturesContext CreateDbContext(string[] args) => new();
}
