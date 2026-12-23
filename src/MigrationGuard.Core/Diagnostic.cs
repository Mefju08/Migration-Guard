namespace MigrationGuard.Core;

/// <summary>
/// A single rule violation on a single migration. Immutable; produced by <see cref="IMigrationRule"/>
/// implementations and remapped/filtered by the engine.
/// </summary>
/// <param name="RuleId">The rule that produced this, e.g. <c>"MC0003"</c>.</param>
/// <param name="Severity">Effective severity (after any config override).</param>
/// <param name="MigrationId">The migration this applies to, e.g. <c>"20260716152343_AddUserIndex"</c>.</param>
/// <param name="Message">What is dangerous and why.</param>
/// <param name="SafeAlternative">Short description of the safe path, if any.</param>
/// <param name="DocsLink">Link to the rule's documentation page, if any.</param>
/// <param name="Location">Where the operation is in the source, usually
/// <see cref="MigrationInfo.LocationOf"/>. When a rule leaves it out, the engine fills in
/// <see cref="MigrationInfo.Location"/>.</param>
public sealed record Diagnostic(
    string RuleId,
    Severity Severity,
    string MigrationId,
    string Message,
    string? SafeAlternative = null,
    string? DocsLink = null,
    SourceLocation? Location = null)
{
    /// <summary>What the release says about the object of the operation. Null when no release was given, or when the
    /// rule does not depend on it.</summary>
    public ReleaseVerdict? Release { get; init; }
}
