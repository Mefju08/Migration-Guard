using System.Text.Json;

namespace MigrationGuard.Core;

/// <summary>
/// Renders migration ids as the baseline JSON that <see cref="BaselineLoader"/> reads back — including
/// the explanatory comments (the loader skips them). Counterpart of hand-writing the file, which for a
/// brownfield project with a long migration history is the main adoption barrier.
/// </summary>
public static class BaselineWriter
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public static string Render(IReadOnlyList<string> migrationIds)
    {
        ArgumentNullException.ThrowIfNull(migrationIds);

        string ids = JsonSerializer.Serialize(
            migrationIds.OrderBy(id => id, StringComparer.Ordinal),
            JsonOptions);

        return "// Migrations that existed before MigrationGuard was adopted — every rule skips them.\n" +
               "// Regenerate: dotnet migration-check --write-baseline <path>, or MigrationCheck.WriteBaseline<TContext>(path).\n" +
               ids + "\n";
    }
}
