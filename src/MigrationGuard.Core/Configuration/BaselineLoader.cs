using System.Text.Json;

namespace MigrationGuard.Core;

/// <summary>
/// Loads a baseline file — a JSON array of migration ids that existed before the tool was adopted
/// and are skipped entirely (SPEC §4).
/// </summary>
public static class BaselineLoader
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    public static IReadOnlySet<string> Load(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        return Parse(File.ReadAllText(path));
    }

    public static IReadOnlySet<string> Parse(string json)
    {
        ArgumentNullException.ThrowIfNull(json);

        string?[]? ids;
        try
        {
            ids = JsonSerializer.Deserialize<string?[]>(json, JsonOptions);
        }
        catch (JsonException ex)
        {
            throw new FormatException($"Baseline file is not a valid JSON array of migration ids: {ex.Message}", ex);
        }

        if (ids is null)
            return new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (Array.IndexOf(ids, null) >= 0)
            throw new FormatException("Baseline file contains a null migration id; every entry must be a string.");

        return new HashSet<string>(ids.Select(id => id!), StringComparer.OrdinalIgnoreCase);
    }
}
