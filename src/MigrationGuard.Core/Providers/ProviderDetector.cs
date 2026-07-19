using System.Reflection;

namespace MigrationGuard.Core;

/// <summary>
/// Best-effort detection of the database provider from the assemblies a migrations assembly references,
/// used only when the caller did not configure a provider. The server version cannot be detected, so a
/// documented default is assumed and a note tells the reader to pin it. Ambiguity (more than one
/// provider referenced) yields no result — MigrationGuard never guesses between providers.
/// </summary>
public static class ProviderDetector
{
    public sealed record Detection(ProviderProfile Provider, string Note);

    private static readonly (string ReferenceName, Func<ProviderProfile> Create, string DisplayName, int Version, string CodeCtor)[] Known =
    [
        ("Npgsql.EntityFrameworkCore.PostgreSQL", () => DbProvider.PostgreSql(ConfigLoader.DefaultPostgreSqlVersion),
            "PostgreSQL", ConfigLoader.DefaultPostgreSqlVersion, "DbProvider.PostgreSql"),
        ("Microsoft.EntityFrameworkCore.SqlServer", () => DbProvider.SqlServer(ConfigLoader.DefaultSqlServerVersion),
            "SQL Server", ConfigLoader.DefaultSqlServerVersion, "DbProvider.SqlServer"),
        ("Pomelo.EntityFrameworkCore.MySql", () => DbProvider.MySql(ConfigLoader.DefaultMySqlVersion),
            "MySQL", ConfigLoader.DefaultMySqlVersion, "DbProvider.MySql"),
    ];

    /// <summary>True only for the "no provider configured" state (an explicit <c>Unknown()</c> that
    /// carries no name), so an explicitly-set unknown or unsupported provider is left alone.</summary>
    public static bool IsUnconfigured(ProviderProfile profile) =>
        profile is UnknownProviderProfile { ActiveProvider: "" };

    public static Detection? TryDetect(Assembly migrationsAssembly)
    {
        ArgumentNullException.ThrowIfNull(migrationsAssembly);
        return TryDetect(migrationsAssembly.GetReferencedAssemblies().Select(a => a.Name));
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
        return new Detection(match.Create(), note);
    }
}
