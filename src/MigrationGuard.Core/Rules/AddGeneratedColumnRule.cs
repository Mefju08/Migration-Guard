using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace MigrationGuard.Core;

/// <summary>
/// MC0013 — adding a stored generated (computed, persisted) column. PostgreSQL rewrites the entire
/// table and its indexes. Provider-aware. Default severity: Error. A virtual generated column never
/// requires a rewrite and is not flagged.
/// </summary>
internal sealed class AddGeneratedColumnRule : IMigrationRule
{
    public string Id => RuleIds.MC0013;

    public IEnumerable<Diagnostic> Analyze(MigrationInfo migration, AnalysisContext ctx)
    {
        if (!ctx.Provider.AddStoredGeneratedColumnRewrites)
            yield break;

        foreach (MigrationOperation op in Ops.OnExistingTables(migration.UpOperations))
        {
            if (op is AddColumnOperation { ComputedColumnSql: not null, IsStored: true } add)
            {
                yield return new Diagnostic(
                    Id,
                    Severity.Error,
                    migration.Id,
                    $"Adds stored generated column \"{add.Name}\" to \"{add.Table}\". This rewrites the entire table and its indexes.",
                    ctx.Provider.AddStoredGeneratedColumnSafeAlternative,
                    RuleDocs.Link(Id),
                    migration.LocationOf(op));
            }
        }
    }
}
