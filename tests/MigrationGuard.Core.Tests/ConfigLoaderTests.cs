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
    public void Parse_MySqlProvider_ResolvesToMySqlProfileWithDefaultVersion()
    {
        MigrationGuardConfiguration config = ConfigLoader.Parse("""{ "provider": "mysql" }""");

        MySqlProfile provider = Assert.IsType<MySqlProfile>(config.Provider);
        Assert.Equal(ConfigLoader.DefaultMySqlVersion, provider.Version);
    }

    [Fact]
    public void Parse_MySqlWithVersion_UsesIt()
    {
        MigrationGuardConfiguration config = ConfigLoader.Parse("""{ "provider": "mysql", "providerVersion": 8 }""");

        MySqlProfile provider = Assert.IsType<MySqlProfile>(config.Provider);
        Assert.Equal(8, provider.Version);
    }

    [Fact]
    public void Parse_MariaDb_ResolvesToUnknown()
    {
        // MariaDB's online-DDL behavior differs from MySQL and is not verified — it must not silently
        // borrow the MySQL profile.
        MigrationGuardConfiguration config = ConfigLoader.Parse("""{ "provider": "mariadb" }""");

        UnknownProviderProfile provider = Assert.IsType<UnknownProviderProfile>(config.Provider);
        Assert.Equal("mariadb", provider.ActiveProvider);
    }

    [Fact]
    public void Parse_UnsupportedProvider_ResolvesToUnknownCarryingItsName()
    {
        MigrationGuardConfiguration config = ConfigLoader.Parse("""{ "provider": "oracle" }""");

        UnknownProviderProfile provider = Assert.IsType<UnknownProviderProfile>(config.Provider);
        Assert.Equal("oracle", provider.ActiveProvider);
    }

    [Fact]
    public void Parse_SeverityNone_DisablesTheRule()
    {
        MigrationGuardConfiguration config = ConfigLoader.Parse("""{ "severity": { "MC0017": "none" } }""");

        Assert.Equal(Severity.None, config.SeverityOverrides["MC0017"]);
    }

    [Fact]
    public void Parse_InvalidSeverity_ThrowsFormatException()
    {
        const string json = """{ "provider": "postgresql", "severity": { "MC0003": "banana" } }""";

        Assert.Throws<FormatException>(() => ConfigLoader.Parse(json));
    }

    [Theory]
    [InlineData("99")]  // Enum.TryParse accepts it; Enum.IsDefined rejects it.
    [InlineData("2")]   // A defined ordinal — accepted by Enum.TryParse, but its meaning is not a contract.
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("")]
    public void Parse_NumericSeverity_ThrowsFormatException(string value)
    {
        string json = $$"""{ "provider": "postgresql", "severity": { "MC0003": "{{value}}" } }""";

        Assert.Throws<FormatException>(() => ConfigLoader.Parse(json));
    }

    [Fact]
    public void Parse_UnknownTopLevelKey_ThrowsFormatException()
    {
        // A misspelled key (e.g. "provder") must fail loudly rather than be silently ignored.
        Assert.Throws<FormatException>(() => ConfigLoader.Parse("""{ "provder": "postgresql" }"""));
    }

    [Fact]
    public void Parse_NullSeverityValue_ThrowsFormatException()
    {
        Assert.Throws<FormatException>(() => ConfigLoader.Parse("""{ "severity": { "MC0003": null } }"""));
    }

    [Fact]
    public void Parse_UnknownRuleIdInSeverity_ThrowsFormatException()
    {
        // A typo'd rule id like "MC017" silently overriding nothing would be worse than a loud error.
        Assert.Throws<FormatException>(() => ConfigLoader.Parse("""{ "severity": { "MC017": "warning" } }"""));
    }

    [Fact]
    public void Parse_InvalidJson_ThrowsFormatException()
    {
        Assert.Throws<FormatException>(() => ConfigLoader.Parse("{ not json"));
    }
}
