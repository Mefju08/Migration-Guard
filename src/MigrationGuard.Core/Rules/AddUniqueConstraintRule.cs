using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace MigrationGuard.Core;

/// <summary>
/// MC0015 — adding a UNIQUE constraint to an existing table. On PostgreSQL most ADD table_constraint
/// forms take an ACCESS EXCLUSIVE lock (ADD FOREIGN KEY is the documented exception), which blocks
/// reads and writes. A unique index created via CreateIndex is covered by MC0003 instead.
/// Provider-aware. Default severity: Error.
/// </summary>
internal sealed class AddUniqueConstraintRule : IMigrationRule
{
    public string Id => RuleIds.MC0015;

    public IEnumerable<Diagnostic> Analyze(MigrationInfo migration, AnalysisContext ctx)
    {
        if (!ctx.Provider.AddUniqueConstraintLocksTable)
            yield break;

        foreach (MigrationOperation op in Ops.OnExistingTables(migration.UpOperations))
        {
            if (op is AddUniqueConstraintOperation unique)
            {
                yield return new Diagnostic(
                    Id,
                    Severity.Error,
                    migration.Id,
                    $"Adds unique constraint \"{unique.Name}\" to \"{unique.Table}\". {ctx.Provider.AddUniqueConstraintRisk}",
                    ctx.Provider.AddUniqueConstraintSafeAlternative,
                    RuleDocs.Link(Id),
                    migration.LocationOf(op));
            }
        }
    }
}
