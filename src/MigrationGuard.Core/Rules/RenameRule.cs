using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace MigrationGuard.Core;

/// <summary>
/// MC0002 — renaming a column or table. From the perspective of the running old version a rename is
/// a drop + add: it immediately breaks the old code. Provider-agnostic. Default severity: Error.
/// </summary>
internal sealed class RenameRule : IMigrationRule
{
    public string Id => RuleIds.MC0002;

    public IEnumerable<Diagnostic> Analyze(MigrationInfo migration, AnalysisContext ctx)
    {
        foreach (MigrationOperation op in migration.UpOperations)
        {
            switch (op)
            {
                case RenameColumnOperation rename:
                    yield return new Diagnostic(
                        Id,
                        Severity.Error,
                        migration.Id,
                        $"Renames column \"{rename.Name}\" to \"{rename.NewName}\" on \"{rename.Table}\". A rename is drop+add for the running old version.",
                        "Add the new column, dual-write, backfill, switch reads, then drop the old column in a separate release.",
                        RuleDocs.Link(Id),
                        migration.LocationOf(op));
                    break;

                case RenameTableOperation renameTable:
                    yield return new Diagnostic(
                        Id,
                        Severity.Error,
                        migration.Id,
                        $"Renames table \"{renameTable.Name}\" to \"{renameTable.NewName}\". A rename is drop+add for the running old version.",
                        "Introduce the new table and dual-write, migrate readers, then drop the old table in a separate release.",
                        RuleDocs.Link(Id),
                        migration.LocationOf(op));
                    break;
            }
        }
    }
}
