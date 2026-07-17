using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace MigrationGuard.Core;

/// <summary>
/// MC0009 — Up backfills data (an UPDATE) but Down drops the column/table or deletes rows, so rolling
/// back would irreversibly lose the backfilled data. A plain add/drop pair is fine and is not flagged.
/// Provider-agnostic. Default severity: Warning.
/// </summary>
internal sealed class IrreversibleDownRule : IMigrationRule
{
    public string Id => RuleIds.MC0009;

    public IEnumerable<Diagnostic> Analyze(MigrationInfo migration, AnalysisContext ctx)
    {
        bool upBackfills = migration.UpOperations.Any(Ops.IsBackfill);
        bool downDestroys = migration.DownOperations.Any(op =>
            op is DropColumnOperation or DropTableOperation or DeleteDataOperation);

        if (upBackfills && downDestroys)
        {
            yield return new Diagnostic(
                Id,
                Severity.Warning,
                migration.Id,
                "Up backfills data but Down drops/deletes it; rolling this migration back would irreversibly lose the backfilled data.",
                "Make Down preserve data, or accept that this migration is not safely reversible and document it.",
                RuleDocs.Link(Id));
        }
    }
}
