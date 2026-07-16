namespace MigrationGuard.Core;

/// <summary>
/// A single migration-safety rule. Rules are pure and synchronous: they inspect a migration's
/// operations and the analysis context and yield diagnostics. Rules must be provider-aware — a rule
/// that does not apply to the configured provider stays silent (yields nothing).
/// </summary>
public interface IMigrationRule
{
    /// <summary>Stable rule id, e.g. <c>"MC0003"</c>.</summary>
    string Id { get; }

    /// <summary>Inspect one migration and yield any violations.</summary>
    IEnumerable<Diagnostic> Analyze(MigrationInfo migration, AnalysisContext ctx);
}
