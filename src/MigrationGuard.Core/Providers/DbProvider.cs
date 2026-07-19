namespace MigrationGuard.Core;

/// <summary>
/// Factory for provider profiles — the public entry point used in configuration
/// (<c>o.Provider = DbProvider.PostgreSql(version: 16)</c>).
/// </summary>
public static class DbProvider
{
    public static ProviderProfile PostgreSql(int version) => new PostgreSqlProfile(version);

    public static ProviderProfile SqlServer(int version) => new SqlServerProfile(version);

    public static ProviderProfile MySql(int version) => new MySqlProfile(version);

    public static ProviderProfile Unknown(string? activeProvider = null) => new UnknownProviderProfile(activeProvider);
}
