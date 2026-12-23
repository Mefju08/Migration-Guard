namespace MigrationGuard.Core;

/// <summary>
/// Engine-level knobs applied around the rules: per-rule severity overrides and the baseline set of
/// migration ids that are not judged. Kept separate from <see cref="AnalysisContext"/> because rules
/// never read these.
/// </summary>
public sealed class AnalysisOptions
{
    public IReadOnlyDictionary<string, Severity> SeverityOverrides { get; init; } =
        new Dictionary<string, Severity>(StringComparer.OrdinalIgnoreCase);

    /// <summary>Migration ids that predate adoption of the tool. They are not judged. The operations of those that are passed
    /// anyway count as the history of the columns, before those of the judged ones.</summary>
    public IReadOnlySet<string> Baseline { get; init; } =
        new HashSet<string>(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The analyzed migrations are all pending on the target and will be deployed by one command. Only then can
    /// <see cref="AnalysisContext.TransactionOf"/> tell which migrations share a transaction on EF Core 9: the whole
    /// history of a project was not one deployment.
    /// </summary>
    public bool DeployedTogether { get; init; }

    /// <summary>
    /// Notes to surface in the report ahead of any the engine produces itself — e.g. the caller
    /// auto-detected the provider and wants to say so. Rules never read these.
    /// </summary>
    public IReadOnlyList<string> Notes { get; init; } = Array.Empty<string>();
}
