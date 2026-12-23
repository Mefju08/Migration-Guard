using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace MigrationGuard.Core;

/// <summary>
/// MC0007 — a data change (UPDATE/DELETE) inside a migration. It holds its locks until the transaction commits, and with
/// them the lock of every schema change that came before it. On EF Core 9 those changes can come from another migration
/// of the same deployment. MySQL commits every schema change, so there the problem is what stays after a failure.
/// Default severity: Warning.
/// </summary>
internal sealed class DataAndSchemaRule : IMigrationRule
{
    public string Id => RuleIds.MC0007;

    public IEnumerable<Diagnostic> Analyze(MigrationInfo migration, AnalysisContext ctx)
    {
        var onExistingTables = Ops.OnExistingTables(migration.UpOperations).ToHashSet<MigrationOperation>(ReferenceEqualityComparer.Instance);
        // Those that run outside of a transaction last. Rows of a new table are nobody's, but the locks taken before are.
        (MigrationOperation Operation, MigrationInfo[] ChangeSchema)[] candidates =
        [
            .. migration.UpOperations
                .Where(op => Ops.IsUpdateOrDelete(op, ctx.Provider))
                .OrderBy(op => ctx.Provider.RunsOutsideTransaction(op, migration))
                .Select(op => (Operation: op, ChangeSchema: SchemaChangesBefore(op, migration, ctx)))
                .Where(candidate => candidate.ChangeSchema.Length > 0 || onExistingTables.Contains(candidate.Operation)),
        ];
        if (candidates.Length == 0)
            yield break;

        (MigrationOperation dataChange, MigrationInfo[] changeSchema) =
            candidates[Math.Max(0, Array.FindIndex(candidates, candidate => candidate.ChangeSchema.Length > 0))];
        string[] others = [.. changeSchema.Where(other => other != migration).Select(other => $"\"{other.Id}\"")];

        string message = (changeSchema.Length, others.Length) switch
        {
            _ when ctx.Provider.CommitsEverySchemaChange && migration.UpOperations.Any(Ops.IsSchemaChange) =>
                $"Mixes a data change (UPDATE/DELETE) with schema changes in one migration. {ctx.Provider.DisplayName} commits at every schema change, " +
                "so if a later step fails, the earlier ones stay, and the next deployment runs them again. " +
                "The data change also holds its row locks until it is done and cannot be batched.",
            (0, _) when ctx.Provider.RunsOutsideTransaction(dataChange, migration) =>
                "Runs a data change (UPDATE/DELETE) inside a migration, outside of the transaction; it holds its row locks until the statement is done, and the deployment waits for it.",
            (0, _) => "Runs a data change (UPDATE/DELETE) inside a migration; it holds row locks for the whole transaction and cannot be batched.",
            (_, 0) => "Mixes a data change (UPDATE/DELETE) with schema changes in one migration; the data change holds schema locks for the whole transaction.",
            _ => $"Runs a data change (UPDATE/DELETE) in one transaction with the schema changes of {string.Join(", ", others)}"
                + (others.Length < changeSchema.Length ? " and of this migration" : "")
                + ": EF Core 9 commits pending migrations together, so the schema locks are held until all of them are done.",
        };

        yield return new Diagnostic(
            Id,
            Severity.Warning,
            migration.Id,
            message,
            "Move the data change out of the migration into a separate, batched, out-of-band job that commits in chunks.",
            RuleDocs.Link(Id),
            migration.LocationOf(dataChange));
    }

    /// <summary>The migrations whose schema changes hold a lock on an existing table while the data changes. What comes
    /// later takes its lock when the data change is done.</summary>
    private static MigrationInfo[] SchemaChangesBefore(MigrationOperation dataChange, MigrationInfo migration, AnalysisContext ctx)
    {
        if (ctx.Provider.CommitsEverySchemaChange)
            return [];

        TransactionOperation[] before =
            [.. ctx.TransactionOf(migration, dataChange).TakeWhile(o => !ReferenceEquals(o.Operation, dataChange))];
        var locking = Ops.OnExistingTables(before.Select(o => o.Operation)).Where(Ops.IsSchemaChange)
            .ToHashSet<MigrationOperation>(ReferenceEqualityComparer.Instance);
        return [.. before.Where(o => locking.Contains(o.Operation)).Select(o => o.Migration).Distinct()];
    }
}
