using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace MigrationGuard.Core;

/// <summary>
/// MC0007 — a data change (UPDATE/DELETE) inside a migration. It holds its locks until the transaction
/// commits; when the transaction also changes the schema, it holds the schema locks too. On EF Core 9 those
/// changes can come from another migration of the same deployment. Provider-agnostic. Default severity: Warning.
/// </summary>
internal sealed class DataAndSchemaRule : IMigrationRule
{
    public string Id => RuleIds.MC0007;

    public IEnumerable<Diagnostic> Analyze(MigrationInfo migration, AnalysisContext ctx)
    {
        // The first data change of every transaction, those that run outside of one last.
        var candidates = new List<(MigrationOperation Operation, MigrationInfo[] ChangeSchema)>();
        var seen = new HashSet<MigrationOperation>(ReferenceEqualityComparer.Instance);
        foreach (MigrationOperation op in migration.UpOperations
            .Where(Ops.IsUpdateOrDelete)
            .OrderBy(op => ctx.Provider.RunsOutsideTransaction(op, migration)))
        {
            if (seen.Contains(op))
                continue;

            IReadOnlyList<TransactionOperation> transaction = ctx.TransactionOf(migration, op);
            seen.UnionWith(transaction.Select(o => o.Operation));
            candidates.Add((op, [.. transaction.Where(o => Ops.IsSchemaChange(o.Operation)).Select(o => o.Migration).Distinct()]));
        }

        if (candidates.Count == 0)
            yield break;

        (MigrationOperation dataChange, MigrationInfo[] changeSchema) =
            candidates[Math.Max(0, candidates.FindIndex(candidate => candidate.ChangeSchema.Length > 0))];
        string[] others = [.. changeSchema.Where(other => other != migration).Select(other => $"\"{other.Id}\"")];

        string message = (changeSchema.Length, others.Length) switch
        {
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
}
