using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace MigrationGuard.Core;

/// <summary>
/// MC0006 — adding a foreign key to an existing table. Validating existing rows takes a lock that
/// blocks writes (SHARE ROW EXCLUSIVE on PostgreSQL). Provider-aware. Default severity: Warning.
/// Foreign keys declared inside a CreateTable are ignored (a brand-new table has no rows to validate).
/// </summary>
internal sealed class AddForeignKeyRule : IMigrationRule
{
    public string Id => RuleIds.MC0006;

    public IEnumerable<Diagnostic> Analyze(MigrationInfo migration, AnalysisContext ctx)
    {
        if (!ctx.Provider.AddForeignKeyValidatesUnderLock)
            yield break;

        foreach (MigrationOperation op in Ops.OnExistingTables(migration.UpOperations))
        {
            if (op is AddForeignKeyOperation fk)
            {
                yield return new Diagnostic(
                    Id,
                    Severity.Warning,
                    migration.Id,
                    $"Adds foreign key \"{fk.Name}\" on \"{fk.Table}\". {ctx.Provider.AddForeignKeyRisk}",
                    ctx.Provider.AddForeignKeySafeAlternative,
                    RuleDocs.Link(Id),
                    migration.LocationOf(op));
            }
        }
    }
}
