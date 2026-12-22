using System.Text.Json;
using System.Text.Json.Serialization;

namespace MigrationGuard.Core;

/// <summary>Loads and resolves <c>migrationguard.json</c> into a <see cref="MigrationGuardConfiguration"/>.</summary>
public static class ConfigLoader
{
    /// <summary>PostgreSQL major version assumed when the config names the provider but omits a version.</summary>
    public const int DefaultPostgreSqlVersion = 16;

    /// <summary>SQL Server major version assumed when the config names the provider but omits a version.</summary>
    public const int DefaultSqlServerVersion = 2022;

    /// <summary>MySQL major version assumed when the config names the provider but omits a version.</summary>
    public const int DefaultMySqlVersion = 8;

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        // Fail closed on a misspelled top-level key (e.g. "provder") rather than silently ignore it —
        // a safety config that looks applied but isn't is worse than a loud parse error.
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    };

    public static MigrationGuardConfiguration Load(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        return Parse(File.ReadAllText(path));
    }

    public static MigrationGuardConfiguration Parse(string json)
    {
        ArgumentNullException.ThrowIfNull(json);

        ConfigFileDto dto = Deserialize(json);

        return new MigrationGuardConfiguration
        {
            Provider = ResolveProvider(dto),
            LargeTables = dto.LargeTables ?? Array.Empty<string>(),
            SeverityOverrides = ResolveSeverityOverrides(dto.Severity),
            BaselinePath = string.IsNullOrWhiteSpace(dto.Baseline) ? null : dto.Baseline,
        };
    }

    private static ConfigFileDto Deserialize(string json)
    {
        try
        {
            return JsonSerializer.Deserialize<ConfigFileDto>(json, JsonOptions) ?? new ConfigFileDto();
        }
        catch (JsonException ex)
        {
            throw new FormatException($"migrationguard.json is not valid JSON: {ex.Message}", ex);
        }
    }

    private static ProviderProfile ResolveProvider(ConfigFileDto dto)
    {
        ProviderProfile provider = dto.Provider?.Trim().ToLowerInvariant() switch
        {
            "postgresql" or "postgres" or "npgsql" => DbProvider.PostgreSql(dto.ProviderVersion ?? DefaultPostgreSqlVersion),
            "sqlserver" or "mssql" or "sql-server" =>
                DbProvider.SqlServer(dto.ProviderVersion ?? DefaultSqlServerVersion, ResolveEdition(dto.Edition)),
            "mysql" => DbProvider.MySql(dto.ProviderVersion ?? DefaultMySqlVersion),
            // "mariadb" is deliberately NOT mapped: its online-DDL behavior differs from MySQL and is
            // not verified here, so it falls through to Unknown (only provider-agnostic rules run).
            null or "" => DbProvider.Unknown(),
            _ => DbProvider.Unknown(dto.Provider),
        };

        // Without a provider, detection would create a profile of its own and lose the edition.
        if (dto.Edition is not null && provider is not SqlServerProfile)
        {
            throw new FormatException(
                "\"edition\" in migrationguard.json is only for SQL Server and requires \"provider\": \"sqlserver\".");
        }

        return provider;
    }

    private static SqlServerEdition? ResolveEdition(string? edition) => edition?.Trim().ToLowerInvariant() switch
    {
        null => null,
        "enterprise" => SqlServerEdition.Enterprise,
        "standard" => SqlServerEdition.Standard,
        _ => throw new FormatException(
            $"Unknown edition \"{edition}\" in migrationguard.json. Expected \"enterprise\" (also for Developer and Evaluation) " +
            "or \"standard\" (also for Web and Express)."),
    };

    private static IReadOnlyDictionary<string, Severity> ResolveSeverityOverrides(Dictionary<string, string>? severity)
    {
        var overrides = new Dictionary<string, Severity>(StringComparer.OrdinalIgnoreCase);
        if (severity is null)
            return overrides;

        foreach ((string ruleId, string? value) in severity)
        {
            if (!RuleIds.All.Contains(ruleId))
                throw new FormatException($"Unknown rule id \"{ruleId}\" in migrationguard.json severity overrides. Expected one of {string.Join(", ", RuleIds.All)}.");

            if (!TryParseSeverity(value, out Severity parsed))
                throw new FormatException($"Invalid severity \"{value}\" for rule \"{ruleId}\" in migrationguard.json. Expected Error, Warning, Info or None (None disables the rule).");

            overrides[ruleId] = parsed;
        }

        return overrides;
    }

    /// <summary>
    /// Accepts only the documented severity names. <see cref="Enum.TryParse{TEnum}(string, bool, out TEnum)"/>
    /// also accepts numeric strings ("2"), whose meaning would silently track the enum's underlying
    /// values — a config must never depend on those.
    /// </summary>
    private static bool TryParseSeverity(string? value, out Severity severity)
    {
        severity = default;
        if (value is null)
            return false;

        string trimmed = value.Trim();

        if (trimmed.Length == 0 || !trimmed.All(char.IsLetter))
            return false;

        return Enum.TryParse(trimmed, ignoreCase: true, out severity) && Enum.IsDefined(severity);
    }
}
