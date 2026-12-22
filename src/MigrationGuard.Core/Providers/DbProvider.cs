namespace MigrationGuard.Core;

/// <summary>
/// Factory for provider profiles — the public entry point used in configuration
/// (<c>o.Provider = DbProvider.PostgreSql(version: 16)</c>).
/// </summary>
public static class DbProvider
{
    public static ProviderProfile PostgreSql(int version) => new PostgreSqlProfile(version);

    /// <param name="version">Major version, e.g. 2022.</param>
    /// <param name="edition">Decides about online operations. Without it the advice covers both kinds of edition.</param>
    public static ProviderProfile SqlServer(int version, SqlServerEdition? edition = null) => new SqlServerProfile(version, edition);

    public static ProviderProfile MySql(int version) => new MySqlProfile(version);

    public static ProviderProfile Unknown(string? activeProvider = null) => new UnknownProviderProfile(activeProvider);
}
