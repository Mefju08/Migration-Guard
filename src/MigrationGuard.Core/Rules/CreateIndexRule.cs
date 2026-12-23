using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace MigrationGuard.Core;

/// <summary>
/// MC0003 — creating an index. A plain CREATE INDEX built by EF Core runs inside the migration
/// transaction and locks out writes while the index is built. Provider-aware: fires only when the
/// provider profile reports that index creation blocks writes (so unknown providers stay silent).
/// EF Core itself has no "concurrent" index, but the providers express one as an annotation on the
/// operation (<see cref="ProviderProfile.NonBlockingIndexAnnotation"/>); when it is <c>true</c>, the
/// provider generates the non-blocking build and the rule stays silent, unless that build shares a transaction with an
/// earlier operation that keeps a lock, or the server rejects it
/// (<see cref="ProviderProfile.NonBlockingIndexFailure"/>). Default severity: Error, for
/// an online build that shares its transaction Warning.
/// </summary>
internal sealed class CreateIndexRule : IMigrationRule
{
    public string Id => RuleIds.MC0003;

    public IEnumerable<Diagnostic> Analyze(MigrationInfo migration, AnalysisContext ctx)
    {
        if (!ctx.Provider.IndexCreationBlocksWrites)
            yield break;

        // An index the server rejects stops the migration on a new table, too.
        HashSet<MigrationOperation> onExistingTables =
            Ops.OnExistingTables(migration.UpOperations).ToHashSet<MigrationOperation>(ReferenceEqualityComparer.Instance);
        foreach (CreateIndexOperation index in migration.UpOperations.OfType<CreateIndexOperation>())
        {
            bool isOnline = IsBuiltOnline(index, ctx);
            string? failure = isOnline ? ctx.Provider.NonBlockingIndexFailure : null;
            if ((failure ?? (onExistingTables.Contains(index) ? RiskOf(index, migration, ctx) : null)) is not { } risk)
                continue;

            yield return new Diagnostic(
                Id,
                // Raw SQL and data changes before an online build only may lock a table, and no project of the corpus has one.
                isOnline && failure is null ? Severity.Warning : Severity.Error,
                migration.Id,
                $"Creates index \"{index.Name}\" on \"{index.Table}\". {risk}",
                ctx.Provider.ConcurrentIndexSafeAlternative,
                RuleDocs.Link(Id),
                migration.LocationOf(index));
        }
    }

    private static bool IsBuiltOnline(CreateIndexOperation index, AnalysisContext ctx) =>
        Ops.HasTrueAnnotation(index, ctx.Provider.NonBlockingIndexAnnotation);

    /// <summary>Why the build blocks others, or null when it does not.</summary>
    private static string? RiskOf(CreateIndexOperation index, MigrationInfo migration, AnalysisContext ctx)
    {
        if (!IsBuiltOnline(index, ctx))
            return $"On {ctx.Provider.DisplayName} a plain index build holds table locks for the duration of the build.";

        if (Ops.LockBefore(index, migration, ctx) is not { } earlier)
            return null;

        string locks = earlier.Operation is SqlOperation or UpdateDataOperation or DeleteDataOperation
            ? "may lock a table"
            : "locks a table";
        return $"It is built online, but an earlier operation of the same transaction {locks} until the transaction ends, " +
            $"so others wait for the whole build: {Describe(earlier, migration)}.";
    }

    /// <summary>E.g. <c>AddColumn on "Orders" in migration "20260101_AddNote"</c>.</summary>
    private static string Describe(TransactionOperation earlier, MigrationInfo migration)
    {
        string kind = earlier.Operation is SqlOperation ? "raw SQL" : earlier.Operation.GetType().Name.Replace("Operation", "", StringComparison.Ordinal);
        string table = Ops.LockedTableOf(earlier.Operation) is { } name ? $" on \"{name.Name}\"" : "";
        string parent = earlier.Operation is CreateTableOperation ? ", with a foreign key to an existing table" : "";
        return kind + table + parent + (earlier.Migration == migration ? "" : $" in migration \"{earlier.Migration.Id}\"");
    }
}
