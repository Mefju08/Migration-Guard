namespace MigrationGuard.Core;

/// <summary>
/// Engine-level knobs applied around the rules: per-rule severity overrides and the baseline set of
/// migration ids to skip entirely. Kept separate from <see cref="AnalysisContext"/> because rules
/// never read these.
/// </summary>
public sealed class AnalysisOptions
{
    public IReadOnlyDictionary<string, Severity> SeverityOverrides { get; init; } =
        new Dictionary<string, Severity>(StringComparer.OrdinalIgnoreCase);

    /// <summary>Migration ids that predate adoption of the tool; skipped entirely.</summary>
    public IReadOnlySet<string> Baseline { get; init; } =
        new HashSet<string>(StringComparer.OrdinalIgnoreCase);
}
