extern alias Oracle;
extern alias Pomelo;

using Microsoft.EntityFrameworkCore;
using MigrationGuard.Core;
using MigrationGuard.Fixtures;

namespace MigrationGuard.Testing.Tests;

public class DefaultColumnTypeTests
{
    [Fact]
    public void PostgreSql_MatchesNpgsql()
    {
        using var context = new FixturesContextFactory().CreateDbContext([]);

        Assert.Equal(13, DefaultColumnTypeCheck.AssertSameSql(context, DbProvider.PostgreSql(16)).Count);
    }

    [Fact]
    public void SqlServer_MatchesItsProvider()
    {
        using var context = new SqlServerFixturesContextFactory().CreateDbContext([]);

        Assert.Equal(16, DefaultColumnTypeCheck.AssertSameSql(context, DbProvider.SqlServer(2022)).Count);
    }

    [Fact]
    public void MySql_MatchesPomelo() => AssertMySql<Pomelo::MigrationGuard.FixturesMySql.GadgetContext>();

    [Fact]
    public void MySql_MatchesOracle() => AssertMySql<Oracle::MigrationGuard.FixturesMySql.GadgetContext>();

    private static void AssertMySql<TContext>() where TContext : DbContext, new()
    {
        using var context = new TContext();

        Assert.Equal(13, DefaultColumnTypeCheck.AssertSameSql(context, DbProvider.MySql(8)).Count);
    }
}
