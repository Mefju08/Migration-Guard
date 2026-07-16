namespace MigrationGuard.Core;

/// <summary>
/// Fluent options for the test-assertion API: <c>MigrationCheck.Assert&lt;T&gt;(o =&gt; { ... })</c>.
/// Mutable builder; call <see cref="Build"/> to snapshot into an immutable
/// <see cref="MigrationGuardConfiguration"/>.
/// </summary>
public sealed class MigrationGuardOptions
{
    private readonly Dictionary<string, Severity> _severityOverrides = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Target database. Defaults to unknown (only provider-agnostic rules fire).</summary>
    public ProviderProfile? Provider { get; set; }

    /// <summary>Tables treated as large (stricter rules apply).</summary>
    public IReadOnlyList<string> LargeTables { get; set; } = Array.Empty<string>();

    /// <summary>Path to a baseline JSON file of pre-adoption migration ids to skip.</summary>
    public string? Baseline { get; set; }

    /// <summary>Override a rule's severity, e.g. <c>o.Severity("MC0009", Severity.Warning)</c>.</summary>
    public MigrationGuardOptions Severity(string ruleId, Severity severity)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ruleId);
        _severityOverrides[ruleId] = severity;
        return this;
    }

    public MigrationGuardConfiguration Build() => new()
    {
        Provider = Provider ?? DbProvider.Unknown(),
        LargeTables = LargeTables,
        SeverityOverrides = new Dictionary<string, Severity>(_severityOverrides, StringComparer.OrdinalIgnoreCase),
        BaselinePath = string.IsNullOrWhiteSpace(Baseline) ? null : Baseline,
    };
}
