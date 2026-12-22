using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace MigrationGuard.Core;

/// <summary>
/// MC0012 — adding a CHECK constraint. Validating existing rows blocks the table; the exact lock and
/// safe path are provider-supplied (PostgreSQL: scan under ACCESS EXCLUSIVE, NOT VALID + VALIDATE;
/// SQL Server: WITH CHECK validation under a Sch-M lock, WITH NOCHECK; MySQL: a copy of the table). Default severity: Error.
/// Constraints declared inside a CreateTable are ignored (a brand-new table has no rows to validate).
/// </summary>
internal sealed class AddCheckConstraintRule : IMigrationRule
{
    public string Id => RuleIds.MC0012;

    public IEnumerable<Diagnostic> Analyze(MigrationInfo migration, AnalysisContext ctx)
    {
        if (!ctx.Provider.AddCheckConstraintValidatesUnderLock)
            yield break;

        foreach (MigrationOperation op in Ops.OnExistingTables(migration.UpOperations))
        {
            if (op is AddCheckConstraintOperation check)
            {
                yield return new Diagnostic(
                    Id,
                    Severity.Error,
                    migration.Id,
                    $"Adds check constraint \"{check.Name}\" to \"{check.Table}\". {ctx.Provider.AddCheckConstraintRisk}",
                    ctx.Provider.AddCheckConstraintSafeAlternative,
                    RuleDocs.Link(Id),
                    migration.LocationOf(op));
            }
        }
    }
}
