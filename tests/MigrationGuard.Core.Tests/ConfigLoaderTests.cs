namespace MigrationGuard.Core.Tests;

public class ConfigLoaderTests
{
    [Fact]
    public void Parse_FullConfig_ResolvesEverything()
    {
        const string json = """
        {
          "provider": "postgresql",
          "providerVersion": 16,
          "largeTables": ["users", "events"],
          "severity": { "MC0003": "warning" },
          "baseline": "migrationguard.baseline.json"
        }
        """;

        MigrationGuardConfiguration config = ConfigLoader.Parse(json);

        PostgreSqlProfile provider = Assert.IsType<PostgreSqlProfile>(config.Provider);
        Assert.Equal(16, provider.Version);
        Assert.Equal(["users", "events"], config.LargeTables);
        Assert.Equal(Severity.Warning, config.SeverityOverrides["MC0003"]);
        Assert.Equal("migrationguard.baseline.json", config.BaselinePath);
    }

    [Fact]
    public void Parse_EmptyObject_ResolvesToUnknownProviderAndDefaults()
    {
        MigrationGuardConfiguration config = ConfigLoader.Parse("{}");

        Assert.IsType<UnknownProviderProfile>(config.Provider);
        Assert.Empty(config.LargeTables);
        Assert.Empty(config.SeverityOverrides);
        Assert.Null(config.BaselinePath);
    }

    [Fact]
    public void Parse_PostgresWithoutVersion_UsesDefaultVersion()
    {
        MigrationGuardConfiguration config = ConfigLoader.Parse("""{ "provider": "postgres" }""");

        PostgreSqlProfile provider = Assert.IsType<PostgreSqlProfile>(config.Provider);
        Assert.Equal(ConfigLoader.DefaultPostgreSqlVersion, provider.Version);
    }

    [Fact]
    public void Parse_SqlServerProvider_ResolvesToSqlServerProfile()
    {
        MigrationGuardConfiguration config = ConfigLoader.Parse("""{ "provider": "sqlserver", "providerVersion": 2019 }""");

        SqlServerProfile provider = Assert.IsType<SqlServerProfile>(config.Provider);
        Assert.Equal(2019, provider.Version);
    }

    [Fact]
    public void Parse_UnsupportedProvider_ResolvesToUnknownCarryingItsName()
    {
        MigrationGuardConfiguration config = ConfigLoader.Parse("""{ "provider": "oracle" }""");

        UnknownProviderProfile provider = Assert.IsType<UnknownProviderProfile>(config.Provider);
        Assert.Equal("oracle", provider.ActiveProvider);
    }

    [Fact]
    public void Parse_InvalidSeverity_ThrowsFormatException()
    {
        const string json = """{ "provider": "postgresql", "severity": { "MC0003": "banana" } }""";

        Assert.Throws<FormatException>(() => ConfigLoader.Parse(json));
    }

    [Fact]
    public void Parse_InvalidJson_ThrowsFormatException()
    {
        Assert.Throws<FormatException>(() => ConfigLoader.Parse("{ not json"));
    }
}
