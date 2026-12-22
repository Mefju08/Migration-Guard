using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using MySql.EntityFrameworkCore.Extensions;

namespace MigrationGuard.FixturesMySql;

public partial class GadgetContext
{
    protected override void OnConfiguring(DbContextOptionsBuilder options) =>
        options.UseMySQL("Server=unused");

    private static void UseAutoIncrement(PropertyBuilder<int> property) => property.UseMySQLAutoIncrementColumn("int");
}
