using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace MigrationGuard.Core;

/// <summary>
/// Everything a rule needs about one migration: its id, the up/down operation lists (the semantic
/// model — see ADR-001), and any <c>[SafeToRun]</c> suppressions. Built by hand in unit tests and
/// from a real <c>Migration</c> instance by the Testing package / Tool.
/// </summary>
public sealed class MigrationInfo
{
    private readonly IReadOnlyDictionary<MigrationOperation, SourceLocation>? _operationLocations;

    public MigrationInfo(
        string id,
        IReadOnlyList<MigrationOperation> upOperations,
        IReadOnlyList<MigrationOperation> downOperations,
        IReadOnlyList<SafeToRunSuppression>? suppressions = null,
        Version? providerPackageVersion = null,
        SourceLocation? location = null,
        IReadOnlyDictionary<MigrationOperation, SourceLocation>? operationLocations = null,
        Version? efCoreVersion = null)
    {
        Id = id ?? throw new ArgumentNullException(nameof(id));
        UpOperations = upOperations ?? throw new ArgumentNullException(nameof(upOperations));
        DownOperations = downOperations ?? throw new ArgumentNullException(nameof(downOperations));
        Suppressions = suppressions ?? Array.Empty<SafeToRunSuppression>();
        ProviderPackageVersion = providerPackageVersion;
        EfCoreVersion = efCoreVersion;
        Location = location;
        _operationLocations = operationLocations;
    }

    /// <summary>Migration id, e.g. <c>"20260716152343_AddUserIndex"</c>.</summary>
    public string Id { get; }

    public IReadOnlyList<MigrationOperation> UpOperations { get; }

    public IReadOnlyList<MigrationOperation> DownOperations { get; }

    public IReadOnlyList<SafeToRunSuppression> Suppressions { get; }

    /// <summary>
    /// Version of the EF Core provider package the migrations assembly was compiled against, or null when
    /// unknown (hand-built migrations, or an assembly that uses no type of the provider). Some provider
    /// behavior depends on it, not on the database version.
    /// </summary>
    public Version? ProviderPackageVersion { get; }

    /// <summary>
    /// Version of <c>Microsoft.EntityFrameworkCore.Relational</c> the migrations assembly was compiled against, or
    /// null when unknown (hand-built migrations). It decides which migrations share a transaction: EF Core 9 runs all
    /// pending ones in one, every other version gives each its own.
    /// </summary>
    public Version? EfCoreVersion { get; }

    /// <summary>The first line of <c>Up</c>, or null when unknown (hand-built migrations, or an assembly
    /// without readable debug symbols).</summary>
    public SourceLocation? Location { get; }

    /// <summary>The statement in <c>Up</c> that added <paramref name="operation"/>, or null when unknown.</summary>
    public SourceLocation? LocationOf(MigrationOperation operation)
    {
        ArgumentNullException.ThrowIfNull(operation);
        return _operationLocations?.GetValueOrDefault(operation);
    }

    /// <summary>
    /// True if a <c>[SafeToRun]</c> annotation suppresses the given rule for this migration. An annotation
    /// without a reason suppresses nothing.
    /// </summary>
    public bool IsSuppressed(string ruleId) => FindSuppression(ruleId) is not null;

    /// <summary>The annotation in effect for the rule: the first one that records a reason.</summary>
    internal SafeToRunSuppression? FindSuppression(string ruleId) =>
        Suppressions.FirstOrDefault(s =>
            s.HasReason && string.Equals(s.RuleId, ruleId, StringComparison.OrdinalIgnoreCase));
}
