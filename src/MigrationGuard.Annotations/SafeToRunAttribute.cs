namespace MigrationGuard.Annotations;

/// <summary>
/// Suppresses a specific MigrationGuard rule for the annotated migration. The reason is required
/// so the escape hatch stays auditable (who decided this is safe, and why): with an empty or
/// whitespace-only reason the attribute suppresses nothing, and the report says so.
/// </summary>
/// <example>
/// <code>
/// [SafeToRun("MC0003", "table has 200 rows, verified 2026-07-12")]
/// public partial class AddUserIndex : Migration { }
/// </code>
/// </example>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = true, Inherited = false)]
public sealed class SafeToRunAttribute : Attribute
{
    public SafeToRunAttribute(string ruleId, string reason)
    {
        RuleId = ruleId ?? throw new ArgumentNullException(nameof(ruleId));
        Reason = reason ?? throw new ArgumentNullException(nameof(reason));
    }

    /// <summary>The rule to suppress, e.g. <c>"MC0003"</c>.</summary>
    public string RuleId { get; }

    /// <summary>Human-readable justification recorded next to the code. Must not be blank.</summary>
    public string Reason { get; }
}
