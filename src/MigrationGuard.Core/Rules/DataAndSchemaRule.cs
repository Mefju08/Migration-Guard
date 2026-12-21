using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace MigrationGuard.Core;

/// <summary>
/// MC0007 — a data change (UPDATE/DELETE) inside a migration. The migration runs in a single
/// transaction, so the data change holds locks for its whole duration; when it is mixed with schema
/// changes it holds the schema locks too. Provider-agnostic. Default severity: Warning.
/// </summary>
internal sealed class DataAndSchemaRule : IMigrationRule
{
    public string Id => RuleIds.MC0007;

    public IEnumerable<Diagnostic> Analyze(MigrationInfo migration, AnalysisContext ctx)
    {
        MigrationOperation? dataChange = migration.UpOperations.FirstOrDefault(Ops.IsUpdateOrDelete);
        if (dataChange is null)
            yield break;

        bool hasSchemaChange = migration.UpOperations.Any(Ops.IsSchemaChange);

        string message = hasSchemaChange
            ? "Mixes a data change (UPDATE/DELETE) with schema changes in one migration; the data change holds schema locks for the whole transaction."
            : "Runs a data change (UPDATE/DELETE) inside a migration; it holds row locks for the whole transaction and cannot be batched.";

        yield return new Diagnostic(
            Id,
            Severity.Warning,
            migration.Id,
            message,
            "Move the data change out of the migration into a separate, batched, out-of-band job that commits in chunks.",
            RuleDocs.Link(Id),
            migration.LocationOf(dataChange));
    }
}
