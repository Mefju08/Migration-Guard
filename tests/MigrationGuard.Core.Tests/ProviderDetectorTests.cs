namespace MigrationGuard.Core.Tests;

public class ProviderDetectorTests
{
    [Fact]
    public void TryDetect_SingleNpgsqlReference_DetectsPostgres()
    {
        ProviderDetector.Detection? detection = ProviderDetector.TryDetect(
            ["System.Runtime", "Npgsql.EntityFrameworkCore.PostgreSQL", "SomeApp"]);

        PostgreSqlProfile provider = Assert.IsType<PostgreSqlProfile>(detection!.Provider);
        Assert.Equal(ConfigLoader.DefaultPostgreSqlVersion, provider.Version);
    }

    [Fact]
    public void TryDetect_SingleSqlServerReference_DetectsSqlServer()
    {
        ProviderDetector.Detection? detection = ProviderDetector.TryDetect(
            ["Microsoft.EntityFrameworkCore.SqlServer"]);

        SqlServerProfile provider = Assert.IsType<SqlServerProfile>(detection!.Provider);
        Assert.Equal(ConfigLoader.DefaultSqlServerVersion, provider.Version);
    }

    [Fact]
    public void TryDetect_SinglePomeloReference_DetectsMySql()
    {
        ProviderDetector.Detection? detection = ProviderDetector.TryDetect(
            ["Pomelo.EntityFrameworkCore.MySql"]);

        MySqlProfile provider = Assert.IsType<MySqlProfile>(detection!.Provider);
        Assert.Equal(ConfigLoader.DefaultMySqlVersion, provider.Version);
    }

    [Fact]
    public void TryDetect_NoProviderReference_ReturnsNull()
    {
        Assert.Null(ProviderDetector.TryDetect(["System.Runtime", "Microsoft.EntityFrameworkCore", "MyApp"]));
    }

    [Fact]
    public void TryDetect_MultipleProviderReferences_ReturnsNull()
    {
        // Ambiguous — never guess between providers (this is also the shared Fixtures assembly's case).
        Assert.Null(ProviderDetector.TryDetect(
            ["Npgsql.EntityFrameworkCore.PostgreSQL", "Microsoft.EntityFrameworkCore.SqlServer"]));
    }

    [Fact]
    public void TryDetect_Note_NamesProviderVersionAndHowToPinIt()
    {
        ProviderDetector.Detection detection = ProviderDetector.TryDetect(
            ["Npgsql.EntityFrameworkCore.PostgreSQL"])!;

        Assert.Contains("auto-detected as PostgreSQL", detection.Note);
        Assert.Contains("assuming version 16", detection.Note);
        Assert.Contains("DbProvider.PostgreSql(16)", detection.Note);
    }

    [Fact]
    public void IsUnconfigured_TrueOnlyForEmptyUnknown()
    {
        Assert.True(ProviderDetector.IsUnconfigured(DbProvider.Unknown()));
        Assert.False(ProviderDetector.IsUnconfigured(DbProvider.Unknown("oracle")));
        Assert.False(ProviderDetector.IsUnconfigured(DbProvider.PostgreSql(16)));
        Assert.False(ProviderDetector.IsUnconfigured(DbProvider.MySql(8)));
    }
}
