using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace MigrationGuard.Core;

/// <summary>
/// Everything a rule needs about one migration: its id, the up/down operation lists (the semantic
/// model — see ADR-001), and any <c>[SafeToRun]</c> suppressions. Built by hand in unit tests and
/// from a real <c>Migration</c> instance by the Testing package / Tool.
/// </summary>
public sealed class MigrationInfo
{
    public MigrationInfo(
        string id,
        IReadOnlyList<MigrationOperation> upOperations,
        IReadOnlyList<MigrationOperation> downOperations,
        IReadOnlyList<SafeToRunSuppression>? suppressions = null,
        Type? migrationType = null)
    {
        Id = id ?? throw new ArgumentNullException(nameof(id));
        UpOperations = upOperations ?? throw new ArgumentNullException(nameof(upOperations));
        DownOperations = downOperations ?? throw new ArgumentNullException(nameof(downOperations));
        Suppressions = suppressions ?? Array.Empty<SafeToRunSuppression>();
        MigrationType = migrationType;
    }

    /// <summary>Migration id, e.g. <c>"20260716152343_AddUserIndex"</c>.</summary>
    public string Id { get; }

    /// <summary>The migration's CLR type, when known (null for hand-built test fixtures).</summary>
    public Type? MigrationType { get; }

    public IReadOnlyList<MigrationOperation> UpOperations { get; }

    public IReadOnlyList<MigrationOperation> DownOperations { get; }

    public IReadOnlyList<SafeToRunSuppression> Suppressions { get; }

    /// <summary>True if a <c>[SafeToRun]</c> annotation suppresses the given rule for this migration.</summary>
    public bool IsSuppressed(string ruleId) =>
        Suppressions.Any(s => string.Equals(s.RuleId, ruleId, StringComparison.OrdinalIgnoreCase));
}
