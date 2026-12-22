namespace MigrationGuard.Core;

/// <summary>Wire shape of <c>migrationguard.json</c> (SPEC §4). Internal; mapped to
/// <see cref="MigrationGuardConfiguration"/> by <see cref="ConfigLoader"/>.</summary>
internal sealed class ConfigFileDto
{
    public string? Provider { get; init; }
    public int? ProviderVersion { get; init; }
    public string? Edition { get; init; }
    public string[]? LargeTables { get; init; }
    public Dictionary<string, string>? Severity { get; init; }
    public string? Baseline { get; init; }
}
