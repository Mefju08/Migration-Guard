using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace MigrationGuard.Core;

/// <summary>
/// MC0007 — an UPDATE/DELETE (data change) mixed with schema changes in one migration. The whole
/// migration runs in a single transaction, so the data change holds schema locks for its duration.
/// Provider-agnostic. Default severity: Warning.
/// </summary>
public sealed class DataAndSchemaRule : IMigrationRule
{
    public string Id => RuleIds.MC0007;

    public IEnumerable<Diagnostic> Analyze(MigrationInfo migration, AnalysisContext ctx)
    {
        bool hasDataChange = migration.UpOperations.Any(Ops.IsUpdateOrDelete);
        bool hasSchemaChange = migration.UpOperations.Any(Ops.IsSchemaChange);

        if (hasDataChange && hasSchemaChange)
        {
            yield return new Diagnostic(
                Id,
                Severity.Warning,
                migration.Id,
                "Mixes a data change (UPDATE/DELETE) with schema changes in one migration; the data change holds schema locks for the whole transaction.",
                "Move the data change to a separate, batched, out-of-band migration.",
                RuleDocs.Link(Id));
        }
    }
}
