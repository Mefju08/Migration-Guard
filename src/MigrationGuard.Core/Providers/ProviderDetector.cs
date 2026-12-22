using System.Reflection;

namespace MigrationGuard.Core;

/// <summary>
/// Best-effort detection of the database provider from the assemblies a migrations assembly references.
/// When no provider is configured, it finds the database. The server version cannot be detected, so a
/// documented default is assumed and a note tells the reader to pin it. Ambiguity (more than one
/// provider referenced) yields no result — MigrationGuard never guesses between providers. When MySQL is
/// configured, it finds which of the EF Core providers for MySQL the migrations use (<see cref="Resolve(ProviderProfile?, Assembly)"/>).
/// </summary>
public static class ProviderDetector
{
    public sealed record Detection(ProviderProfile Provider, string? Note);

    // The reference is the package's assembly. Its name is also the provider's name in EF Core.
    private static readonly (string ReferenceName, Func<string, ProviderProfile> Create, string DisplayName, int Version, string CodeCtor)[] Known =
    [
        ("Npgsql.EntityFrameworkCore.PostgreSQL", _ => DbProvider.PostgreSql(ConfigLoader.DefaultPostgreSqlVersion),
            "PostgreSQL", ConfigLoader.DefaultPostgreSqlVersion, "DbProvider.PostgreSql"),
        ("Microsoft.EntityFrameworkCore.SqlServer", _ => DbProvider.SqlServer(ConfigLoader.DefaultSqlServerVersion),
            "SQL Server", ConfigLoader.DefaultSqlServerVersion, "DbProvider.SqlServer"),
        .. MySqlProfile.KnownProviders.Select(name => (
            name, (Func<string, ProviderProfile>)(package => new MySqlProfile(ConfigLoader.DefaultMySqlVersion, package)),
            "MySQL", ConfigLoader.DefaultMySqlVersion, "DbProvider.MySql")),
    ];

    /// <summary>True only for the "no provider configured" state (an explicit <c>Unknown()</c> that
    /// carries no name), so an explicitly-set unknown or unsupported provider is left alone.</summary>
    public static bool IsUnconfigured(ProviderProfile profile) =>
        profile is UnknownProviderProfile { ActiveProvider: "" };

    /// <summary>
    /// The provider to analyze the migrations with, or null to keep the configured one. Detects it when none is
    /// configured (null). A configured MySQL gets the name of the package the migrations reference, because MySQL has
    /// several and a migration can ask for the name (<c>ActiveProvider</c>).
    /// </summary>
    public static Detection? Resolve(ProviderProfile? configured, Assembly migrationsAssembly)
    {
        ArgumentNullException.ThrowIfNull(migrationsAssembly);
        return Resolve(configured, NamesOf(migrationsAssembly));
    }

    internal static Detection? Resolve(ProviderProfile? configured, IEnumerable<string?> referencedNames)
    {
        if (configured is null)
            return TryDetect(referencedNames);
        if (configured is not MySqlProfile mySql)
            return null;

        HashSet<string?> names = referencedNames.ToHashSet(StringComparer.OrdinalIgnoreCase);
        string[] packages = [.. MySqlProfile.KnownProviders.Where(names.Contains)];
        return packages switch
        {
            [] => null,
            [var package] => new Detection(new MySqlProfile(mySql.Version, package), Note: null),
            _ => new Detection(
                mySql,
                $"the migrations reference more than one MySQL provider ({string.Join(", ", packages)}), so ActiveProvider is " +
                $"\"{mySql.ActiveProvider}\" in every migration; a migration that asks for another one is not analyzed as it will run."),
        };
    }

    public static Detection? TryDetect(Assembly migrationsAssembly)
    {
        ArgumentNullException.ThrowIfNull(migrationsAssembly);
        return TryDetect(NamesOf(migrationsAssembly));
    }

    internal static Detection? TryDetect(IEnumerable<string?> referencedNames)
    {
        var names = referencedNames.Where(n => n is not null).ToHashSet(StringComparer.OrdinalIgnoreCase);

        var matches = Known.Where(k => names.Contains(k.ReferenceName)).ToArray();
        if (matches.Length != 1)
            return null; // zero -> nothing to detect; two-or-more -> ambiguous, never guess

        var match = matches[0];
        string note =
            $"provider auto-detected as {match.DisplayName} from the migrations assembly's references, " +
            $"assuming version {match.Version} — set it explicitly " +
            $"(o.Provider = {match.CodeCtor}({match.Version}) or \"provider\" in migrationguard.json) to pin the version.";
        ProviderProfile provider = match.Create(match.ReferenceName);
        if (provider is MySqlProfile)
            note += " The rules describe MySQL, not MariaDB; the migrations do not say which of them they run on.";
        if (provider is SqlServerProfile)
        {
            note += " The migrations do not say the edition either; with \"edition\" (SqlServerEdition.Standard or Enterprise) the " +
                "rules know whether online operations work.";
        }

        return new Detection(provider, note);
    }

    private static IEnumerable<string?> NamesOf(Assembly migrationsAssembly) =>
        migrationsAssembly.GetReferencedAssemblies().Select(a => a.Name);
}
