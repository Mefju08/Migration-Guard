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
    private readonly List<IMigrationRule> _rules = [];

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

    /// <summary>
    /// Tag or commit of the version that <b>runs</b> on the database, e.g. from a variable of the pipeline. MC0001 and MC0002
    /// then compare what a migration drops or renames with that version, and its migrations are skipped. Null compares with
    /// nothing. Needs git and a test that runs inside the repository, e.g. in <c>bin</c>; the commit has to be there, which a
    /// shallow CI checkout may lack.
    /// </summary>
    /// <remarks>With a ref that is older than the running version, an object that only the newer one uses looks unused.</remarks>
    public string? ReleaseRef { get; set; }

    /// <summary>
    /// Receives the full report of every run, e.g. <c>output.WriteLine</c>. A passing test shows neither its warnings nor
    /// what was compared with <see cref="ReleaseRef"/>.
    /// </summary>
    public Action<string>? Report { get; set; }

    /// <summary>
    /// Run a project's own rule next to the built-in ones, e.g. <c>o.AddRule(new NoTruncateRule())</c>.
    /// <c>[SafeToRun]</c>, <see cref="Severity"/> and <see cref="Disable"/> work on it by its id; call this
    /// before <see cref="Severity"/> or <see cref="Disable"/> for that id.
    /// </summary>
    /// <exception cref="ArgumentException">The rule's id is blank, already added, or of the form
    /// <c>MC</c> plus four digits, which is reserved for present and future built-in rules.</exception>
    public MigrationGuardOptions AddRule(IMigrationRule rule)
    {
        ArgumentNullException.ThrowIfNull(rule);

        string id = rule.Id;
        if (string.IsNullOrWhiteSpace(id))
            throw new ArgumentException($"{rule.GetType().Name} has no rule id.", nameof(rule));
        if (IsReservedId(id))
            throw new ArgumentException(
                $"Rule id '{id}' is reserved: ids of the form MC0000 belong to MigrationGuard's built-in rules. " +
                "Use your own prefix, e.g. 'APP0001'.", nameof(rule));
        if (IsAdded(id))
            throw new ArgumentException($"A rule with id '{id}' was already added.", nameof(rule));

        _rules.Add(rule);
        return this;
    }

    /// <summary>Override a rule's severity, e.g. <c>o.Severity("MC0009", Severity.Warning)</c>. A rule of
    /// your own must have been added with <see cref="AddRule"/> first.</summary>
    /// <exception cref="ArgumentException">The rule id is not a known rule — a typo silently overriding
    /// nothing would be worse than a loud error.</exception>
    public MigrationGuardOptions Severity(string ruleId, Severity severity)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ruleId);
        if (!RuleIds.All.Contains(ruleId) && !IsAdded(ruleId))
            throw new ArgumentException(
                $"Unknown rule id '{ruleId}'. Expected one of " +
                $"{string.Join(", ", RuleIds.All.Concat(_rules.Select(rule => rule.Id)))}. " +
                "For a rule of your own, call AddRule before Severity or Disable.", nameof(ruleId));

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
        Rules = _rules.ToArray(),
    };

    private bool IsAdded(string ruleId) =>
        _rules.Any(rule => string.Equals(rule.Id, ruleId, StringComparison.OrdinalIgnoreCase));

    private static bool IsReservedId(string ruleId) =>
        ruleId.Length == 6
        && ruleId.StartsWith("MC", StringComparison.OrdinalIgnoreCase)
        && ruleId.Skip(2).All(char.IsAsciiDigit);
}
