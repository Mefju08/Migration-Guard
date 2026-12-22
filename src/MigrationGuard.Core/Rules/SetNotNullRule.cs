using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace MigrationGuard.Core;

/// <summary>
/// MC0004 — making an existing column NOT NULL. The risk wording, severity and safe path are
/// provider-supplied (PostgreSQL: full scan under ACCESS EXCLUSIVE, Error; SQL Server: Sch-M lock for
/// the operation, Warning). Fires only where <see cref="ProviderProfile.AnalyzesSetNotNull"/> is set.
/// </summary>
internal sealed class SetNotNullRule : IMigrationRule
{
    public string Id => RuleIds.MC0004;

    public IEnumerable<Diagnostic> Analyze(MigrationInfo migration, AnalysisContext ctx)
    {
        if (!ctx.Provider.AnalyzesSetNotNull)
            yield break;

        foreach (MigrationOperation op in Ops.OnExistingTables(migration.UpOperations))
        {
            if (op is AlterColumnOperation alter && alter is { IsNullable: false, OldColumn.IsNullable: true })
            {
                yield return new Diagnostic(
                    Id,
                    ctx.Provider.SetNotNullSeverity,
                    migration.Id,
                    $"Makes column \"{alter.Name}\" on \"{alter.Table}\" NOT NULL. {ctx.Provider.SetNotNullRisk}",
                    ctx.Provider.SetNotNullSafeAlternative,
                    RuleDocs.Link(Id),
                    migration.LocationOf(op));
            }
        }
    }
}
