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

    [Theory]
    [InlineData("Pomelo.EntityFrameworkCore.MySql")]
    [InlineData("Microting.EntityFrameworkCore.MySql")]
    [InlineData("MySql.EntityFrameworkCore")]
    public void TryDetect_MySqlPackage_DetectsMySqlUnderTheNameOfThePackage(string package)
    {
        ProviderDetector.Detection? detection = ProviderDetector.TryDetect(["System.Runtime", package]);

        Assert.Equal(package, Assert.IsType<MySqlProfile>(detection?.Provider).ActiveProvider);
        Assert.Contains("DbProvider.MySql(8)", detection!.Note);
    }

    [Fact]
    public void TryDetect_MySql_SaysThatMariaDbIsNotCovered()
    {
        Assert.Contains("MariaDB", ProviderDetector.TryDetect(["Pomelo.EntityFrameworkCore.MySql"])!.Note);
        Assert.DoesNotContain("MariaDB", ProviderDetector.TryDetect(["Npgsql.EntityFrameworkCore.PostgreSQL"])!.Note);
    }

    [Fact]
    public void TryDetect_TwoMySqlPackages_ReturnsNull() =>
        Assert.Null(ProviderDetector.TryDetect(["Pomelo.EntityFrameworkCore.MySql", "MySql.EntityFrameworkCore"]));

    [Theory]
    [InlineData("Pomelo.EntityFrameworkCore.MySql")]
    [InlineData("Microting.EntityFrameworkCore.MySql")]
    [InlineData("MySql.EntityFrameworkCore")]
    public void Resolve_ConfiguredMySql_KeepsTheVersionAndTakesTheNameOfThePackage(string package)
    {
        ProviderDetector.Detection? resolved = ProviderDetector.Resolve(
            DbProvider.MySql(9), [package, "Npgsql.EntityFrameworkCore.PostgreSQL"]);

        MySqlProfile provider = Assert.IsType<MySqlProfile>(resolved?.Provider);
        Assert.Equal((9, package), (provider.Version, provider.ActiveProvider));
        Assert.Null(resolved!.Note);
    }

    [Fact]
    public void Resolve_ConfiguredMySqlWithTwoPackages_KeepsPomeloAndSaysSo()
    {
        ProviderDetector.Detection? resolved = ProviderDetector.Resolve(
            DbProvider.MySql(8), ["Microting.EntityFrameworkCore.MySql", "MySql.EntityFrameworkCore"]);

        Assert.Equal("Pomelo.EntityFrameworkCore.MySql", resolved?.Provider.ActiveProvider);
        Assert.Contains("Microting.EntityFrameworkCore.MySql", resolved!.Note);
        Assert.Contains("MySql.EntityFrameworkCore", resolved.Note);
        Assert.Contains("ActiveProvider", resolved.Note);
    }

    [Fact]
    public void Resolve_ConfiguredProviderWithoutAnythingToAdd_ReturnsNull()
    {
        Assert.Null(ProviderDetector.Resolve(DbProvider.MySql(8), ["System.Runtime"]));
        Assert.Null(ProviderDetector.Resolve(DbProvider.PostgreSql(17), ["Pomelo.EntityFrameworkCore.MySql"]));
        Assert.Null(ProviderDetector.Resolve(DbProvider.Unknown(), ["Pomelo.EntityFrameworkCore.MySql"]));
    }

    [Fact]
    public void Resolve_NothingConfigured_Detects() =>
        Assert.IsType<PostgreSqlProfile>(
            ProviderDetector.Resolve(configured: null, ["Npgsql.EntityFrameworkCore.PostgreSQL"])?.Provider);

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
    public void TryDetect_Note_AsksForTheEditionOnlyOnSqlServer()
    {
        ProviderDetector.Detection sqlServer = ProviderDetector.TryDetect(["Microsoft.EntityFrameworkCore.SqlServer"])!;

        Assert.Contains("\"edition\"", sqlServer.Note);
        Assert.Contains("SqlServerEdition.Standard", sqlServer.Note);
        Assert.DoesNotContain("edition", ProviderDetector.TryDetect(["Npgsql.EntityFrameworkCore.PostgreSQL"])!.Note);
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
