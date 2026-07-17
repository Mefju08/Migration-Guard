using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace MigrationGuard.Core;

/// <summary>
/// MC0012 — adding a CHECK constraint. Validating existing rows scans the table under an
/// ACCESS EXCLUSIVE lock (blocking reads and writes). Provider-aware. Default severity: Error.
/// Constraints declared inside a CreateTable are ignored (a brand-new table has no rows to validate).
/// </summary>
public sealed class AddCheckConstraintRule : IMigrationRule
{
    public string Id => RuleIds.MC0012;

    public IEnumerable<Diagnostic> Analyze(MigrationInfo migration, AnalysisContext ctx)
    {
        if (!ctx.Provider.AddCheckConstraintValidatesUnderLock)
            yield break;

        foreach (MigrationOperation op in migration.UpOperations)
        {
            if (op is AddCheckConstraintOperation check)
            {
                yield return new Diagnostic(
                    Id,
                    Severity.Error,
                    migration.Id,
                    $"Adds check constraint \"{check.Name}\" to \"{check.Table}\". Validating existing rows scans the table under an ACCESS EXCLUSIVE lock.",
                    ctx.Provider.AddCheckConstraintSafeAlternative,
                    RuleDocs.Link(Id));
            }
        }
    }
}
