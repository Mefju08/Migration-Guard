using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using MigrationGuard.SplitFixtures.Domain;

namespace MigrationGuard.SplitFixtures.Migrations;

/// <summary>
/// Design-time factory that points EF at THIS assembly for migrations even though the context is
/// declared in the Domain assembly (MigrationsAssembly). Design-time connection string only; no
/// database is contacted.
/// </summary>
public class SplitContextFactory : IDesignTimeDbContextFactory<SplitContext>
{
    public SplitContext CreateDbContext(string[] args)
    {
        DbContextOptions<SplitContext> options = new DbContextOptionsBuilder<SplitContext>()
            .UseNpgsql(
                "Host=localhost;Database=migrationguard_split;Username=split;Password=split",
                b => b.MigrationsAssembly("MigrationGuard.SplitFixtures.Migrations"))
            .Options;

        return new SplitContext(options);
    }
}
