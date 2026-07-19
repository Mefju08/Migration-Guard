using System.Reflection;

namespace MigrationGuard.Core;

/// <summary>
/// Fluent options for the test-assertion API: <c>MigrationCheck.Assert&lt;T&gt;(o =&gt; { ... })</c>.
/// Mutable builder; call <see cref="Build"/> to snapshot into an immutable
/// <see cref="MigrationGuardConfiguration"/>.
/// </summary>
public sealed class MigrationGuardOptions
{
    private readonly Dictionary<string, Severity> _severityOverrides = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Target database. When left null the provider is auto-detected from the migrations
    /// assembly's references; if it cannot be detected (ambiguous or absent) only provider-agnostic
    /// rules fire. Set it explicitly to pin the provider and its version.</summary>
    public ProviderProfile? Provider { get; set; }

    /// <summary>
    /// Assembly containing the migrations, when they do not live in the DbContext's own assembly
    /// (projects using <c>MigrationsAssembly(...)</c> in the provider configuration). Defaults to the
    /// context's assembly.
    /// </summary>
    public Assembly? MigrationsAssembly { get; set; }

    /// <summary>
    /// Permit a run that finds zero migrations (e.g. a project before its first migration). Default
    /// false: zero migrations is treated as a misconfiguration — usually the migrations live in a
    /// different assembly — and reporting it as "clean" would be a silent false green.
    /// </summary>
    public bool AllowNoMigrations { get; set; }

    /// <summary>Tables treated as large (stricter rules apply).</summary>
    public IReadOnlyList<string> LargeTables { get; set; } = Array.Empty<string>();

    /// <summary>Path to a baseline JSON file of pre-adoption migration ids to skip.</summary>
    public string? Baseline { get; set; }

    /// <summary>Override a rule's severity, e.g. <c>o.Severity("MC0009", Severity.Warning)</c>.</summary>
    /// <exception cref="ArgumentException">The rule id is not a known rule — a typo silently overriding
    /// nothing would be worse than a loud error.</exception>
    public MigrationGuardOptions Severity(string ruleId, Severity severity)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ruleId);
        if (!RuleIds.All.Contains(ruleId))
            throw new ArgumentException(
                $"Unknown rule id '{ruleId}'. Expected one of {string.Join(", ", RuleIds.All)}.", nameof(ruleId));

        _severityOverrides[ruleId] = severity;
        return this;
    }

    /// <summary>
    /// Turn a rule off completely, e.g. <c>o.Disable("MC0017")</c> — shorthand for
    /// <c>Severity(ruleId, Severity.None)</c>. The rule is not run and reports nothing.
    /// </summary>
    public MigrationGuardOptions Disable(string ruleId) => Severity(ruleId, Core.Severity.None);

    public MigrationGuardConfiguration Build() => new()
    {
        Provider = Provider ?? DbProvider.Unknown(),
        LargeTables = LargeTables,
        SeverityOverrides = new Dictionary<string, Severity>(_severityOverrides, StringComparer.OrdinalIgnoreCase),
        BaselinePath = string.IsNullOrWhiteSpace(Baseline) ? null : Baseline,
    };
}
