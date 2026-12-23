namespace MigrationGuard.Core;

/// <summary>
/// Resolved configuration: a provider profile plus the large-table list, severity overrides and the
/// baseline path. Produced by <see cref="ConfigLoader"/> (from <c>migrationguard.json</c>) or built
/// directly by the Testing package's fluent options.
/// </summary>
public sealed class MigrationGuardConfiguration
{
    public ProviderProfile Provider { get; init; } = DbProvider.Unknown();

    public IReadOnlyList<string> LargeTables { get; init; } = Array.Empty<string>();

    public IReadOnlyDictionary<string, Severity> SeverityOverrides { get; init; } =
        new Dictionary<string, Severity>(StringComparer.OrdinalIgnoreCase);

    /// <summary>Path to the baseline JSON file, if configured. Loaded by consumers (Phase 2+).</summary>
    public string? BaselinePath { get; init; }

    /// <summary>The project's own rules (<see cref="MigrationGuardOptions.AddRule"/>), run after the
    /// built-in ones. Always empty for a configuration read from <c>migrationguard.json</c>.</summary>
    public IReadOnlyList<IMigrationRule> Rules { get; internal init; } = Array.Empty<IMigrationRule>();

    internal bool IsDisabled(string ruleId) =>
        SeverityOverrides.TryGetValue(ruleId, out Severity severity) && severity == Severity.None;

    public AnalysisContext CreateContext() => new(Provider, LargeTables);

    public AnalysisOptions CreateOptions(
        IReadOnlySet<string>? baseline = null,
        IReadOnlyList<string>? notes = null,
        bool deployedTogether = false)
    {
        return new AnalysisOptions
        {
            SeverityOverrides = SeverityOverrides,
            Baseline = baseline ?? new HashSet<string>(StringComparer.OrdinalIgnoreCase),
            Notes = notes ?? Array.Empty<string>(),
            DeployedTogether = deployedTogether,
        };
    }

    /// <summary>A copy with a different provider — used when the provider is auto-detected after the
    /// configuration is already built.</summary>
    public MigrationGuardConfiguration WithProvider(ProviderProfile provider) => new()
    {
        Provider = provider,
        LargeTables = LargeTables,
        SeverityOverrides = SeverityOverrides,
        BaselinePath = BaselinePath,
        Rules = Rules,
    };
}
