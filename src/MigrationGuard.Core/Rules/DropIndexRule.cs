using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace MigrationGuard.Core;

/// <summary>
/// MC0018 — dropping an index. On PostgreSQL a normal DROP INDEX acquires an ACCESS EXCLUSIVE lock on
/// the table. It is short whatever the size of the table, but it queues behind running queries and holds up
/// new ones; the safe path is DROP INDEX CONCURRENTLY.
/// Provider-aware: fires only where the profile documents the blocking behavior (SQL Server stays
/// silent — see SqlServerProfile). An operation the provider turns into the concurrent form is not flagged,
/// but only when the migrations were compiled against a provider version known to do so: older ones ignore
/// the annotation and block. The severity comes from the profile (PostgreSQL: Warning).
/// </summary>
internal sealed class DropIndexRule : IMigrationRule
{
    public string Id => RuleIds.MC0018;

    public IEnumerable<Diagnostic> Analyze(MigrationInfo migration, AnalysisContext ctx)
    {
        if (!ctx.Provider.DropIndexLocksTable)
            yield break;

        string? concurrentAnnotation = migration.ProviderPackageVersion?.Major >= ctx.Provider.NonBlockingDropIndexProviderMajorVersion
            ? ctx.Provider.NonBlockingIndexAnnotation
            : null;

        foreach (MigrationOperation op in Ops.OnExistingTables(migration.UpOperations))
        {
            if (op is not DropIndexOperation drop || Ops.HasTrueAnnotation(drop, concurrentAnnotation))
                continue;

            string target = drop.Table is null ? "" : $" on \"{drop.Table}\"";
            yield return new Diagnostic(
                Id,
                ctx.Provider.DropIndexSeverity,
                migration.Id,
                $"Drops index \"{drop.Name}\"{target}. {ctx.Provider.DropIndexRisk}",
                ctx.Provider.ConcurrentDropIndexSafeAlternative,
                RuleDocs.Link(Id),
                migration.LocationOf(op));
        }
    }
}
