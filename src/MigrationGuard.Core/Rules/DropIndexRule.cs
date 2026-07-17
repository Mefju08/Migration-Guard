using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace MigrationGuard.Core;

/// <summary>
/// MC0018 — dropping an index. On PostgreSQL a normal DROP INDEX acquires an ACCESS EXCLUSIVE lock on
/// the table, blocking reads and writes until it completes; the safe path is DROP INDEX CONCURRENTLY.
/// Provider-aware: fires only where the profile documents the blocking behavior (SQL Server stays
/// silent — see SqlServerProfile). Default severity: Error.
/// </summary>
internal sealed class DropIndexRule : IMigrationRule
{
    public string Id => RuleIds.MC0018;

    public IEnumerable<Diagnostic> Analyze(MigrationInfo migration, AnalysisContext ctx)
    {
        if (!ctx.Provider.DropIndexLocksTable)
            yield break;

        foreach (MigrationOperation op in migration.UpOperations)
        {
            if (op is not DropIndexOperation drop)
                continue;

            string target = drop.Table is null ? "" : $" on \"{drop.Table}\"";
            yield return new Diagnostic(
                Id,
                Severity.Error,
                migration.Id,
                $"Drops index \"{drop.Name}\"{target}. {ctx.Provider.DropIndexRisk}",
                ctx.Provider.ConcurrentDropIndexSafeAlternative,
                RuleDocs.Link(Id));
        }
    }
}
