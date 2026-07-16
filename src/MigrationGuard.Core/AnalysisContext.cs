namespace MigrationGuard.Core;

/// <summary>
/// Per-run context handed to every rule. Carries the resolved provider profile and the set of
/// tables the user declared "large" (stricter rules apply). Rules read only this; engine-level
/// concerns (severity overrides, baseline) live in <see cref="AnalysisOptions"/>.
/// </summary>
public sealed class AnalysisContext
{
    public AnalysisContext(ProviderProfile provider, IEnumerable<string>? largeTables = null)
    {
        Provider = provider ?? throw new ArgumentNullException(nameof(provider));
        LargeTables = largeTables is null
            ? new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            : new HashSet<string>(largeTables, StringComparer.OrdinalIgnoreCase);
    }

    public ProviderProfile Provider { get; }

    /// <summary>Case-insensitive set of table names the user flagged as large.</summary>
    public IReadOnlySet<string> LargeTables { get; }

    public bool IsLargeTable(string? table) => table is not null && LargeTables.Contains(table);
}
