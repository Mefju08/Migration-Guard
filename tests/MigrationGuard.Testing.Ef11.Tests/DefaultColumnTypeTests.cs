using Microsoft.EntityFrameworkCore;
using MigrationGuard.Core;
using MigrationGuard.FixturesEf11;
using MigrationGuard.FixturesMySql;
using MigrationGuard.Testing.Tests;

namespace MigrationGuard.Testing.Ef11.Tests;

public class DefaultColumnTypeTests
{
    [Fact]
    public void PostgreSql_MatchesNpgsql()
    {
        using var context = new Ef11ContextFactory().CreateDbContext([]);

        Assert.Equal(13, DefaultColumnTypeCheck.AssertSameSql(context, DbProvider.PostgreSql(16)).Count);
    }

    [Fact]
    public void SqlServer_MatchesItsProvider()
    {
        using var context = new DbContext(new DbContextOptionsBuilder().UseSqlServer("Server=unused").Options);

        Assert.Equal(16, DefaultColumnTypeCheck.AssertSameSql(context, DbProvider.SqlServer(2022)).Count);
    }

    [Fact]
    public void MySql_MatchesMicroting()
    {
        using var context = new GadgetContext();

        Assert.Equal(13, DefaultColumnTypeCheck.AssertSameSql(context, DbProvider.MySql(8)).Count);
    }
}
