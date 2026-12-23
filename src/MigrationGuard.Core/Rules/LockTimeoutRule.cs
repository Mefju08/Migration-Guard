using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace MigrationGuard.Core;

/// <summary>
/// MC0008 — a migration touches a table declared large but sets no lock_timeout, so a blocked
/// statement can queue behind it indefinitely. A foreign key touches its parent, too; a table the migration creates has
/// nobody who waits. Provider-aware (needs a recommendation snippet).
/// Default severity: Info.
/// </summary>
internal sealed class LockTimeoutRule : IMigrationRule
{
    public string Id => RuleIds.MC0008;

    public IEnumerable<Diagnostic> Analyze(MigrationInfo migration, AnalysisContext ctx)
    {
        string? recommendation = ctx.Provider.LockTimeoutRecommendation;
        if (recommendation is null)
            yield break;

        MigrationOperation? onLargeTable = Ops.WithExistingTables(migration.UpOperations)
            .FirstOrDefault(o => (o.OnExistingTable && ctx.IsLargeTable(Ops.TableOf(o.Operation))) || o.ExistingParents.Any(ctx.IsLargeTable))
            .Operation;
        if (onLargeTable is null)
            yield break;

        bool setsLockTimeout = migration.UpOperations.Any(op => op is SqlOperation sql && Ops.MentionsLockTimeout(sql.Sql));
        if (setsLockTimeout)
            yield break;

        yield return new Diagnostic(
            Id,
            Severity.Info,
            migration.Id,
            "Migration touches a large table but sets no lock_timeout; a blocked statement can queue behind it.",
            recommendation,
            RuleDocs.Link(Id),
            migration.LocationOf(onLargeTable));
    }
}
