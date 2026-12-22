using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MigrationGuard.FixturesMySql;

public partial class GadgetContext
{
    protected override void OnConfiguring(DbContextOptionsBuilder options) =>
        options.UseMySql("Server=unused", new MySqlServerVersion(new Version(8, 4, 0)));

    private static void UseAutoIncrement(PropertyBuilder<int> property) => property.UseMySqlIdentityColumn();
}
