using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace MigrationGuard.Core;

/// <summary>
/// MC0014 — adding an identity / auto-incrementing column to an existing table. The database
/// rewrites the entire table. Provider-aware: identity is expressed as a provider annotation
/// (e.g. Npgsql's <c>Npgsql:ValueGenerationStrategy</c>), so the profile recognizes it.
/// Columns created as part of a CreateTable are ignored (a new table has nothing to rewrite).
/// Default severity: Error.
/// </summary>
internal sealed class AddIdentityColumnRule : IMigrationRule
{
    public string Id => RuleIds.MC0014;

    public IEnumerable<Diagnostic> Analyze(MigrationInfo migration, AnalysisContext ctx)
    {
        if (!ctx.Provider.AddIdentityColumnRewrites)
            yield break;

        foreach (MigrationOperation op in Ops.OnExistingTables(migration.UpOperations))
        {
            if (op is AddColumnOperation add && ctx.Provider.IsIdentityColumn(add))
            {
                yield return new Diagnostic(
                    Id,
                    Severity.Error,
                    migration.Id,
                    $"Adds identity/auto-incrementing column \"{add.Name}\" to \"{add.Table}\". {ctx.Provider.AddColumnRewriteRisk}",
                    ctx.Provider.AddIdentityColumnSafeAlternative,
                    RuleDocs.Link(Id),
                    migration.LocationOf(op));
            }
        }
    }
}
