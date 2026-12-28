using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace MigrationGuard.Core;

/// <summary>
/// MC0009 — Up backfills data (an UPDATE) but Down drops that column/table or deletes those rows, so rolling back would
/// irreversibly lose the backfilled data. A plain add/drop pair is fine and is not flagged, and neither is a Down that
/// destroys something else. Provider-agnostic. Severity: Warning when the operations prove the loss; Info when it depends
/// on raw SQL, which is not parsed (SPEC §8).
/// </summary>
internal sealed class IrreversibleDownRule : IMigrationRule
{
    private enum Loss
    {
        None,
        Possible,
        Certain,
    }

    public string Id => RuleIds.MC0009;

    public IEnumerable<Diagnostic> Analyze(MigrationInfo migration, AnalysisContext ctx)
    {
        // SQL Server renames with sp_rename, the others with RENAME. What gets which name is then unknown.
        bool renamesInSql = migration.UpOperations.Concat(migration.DownOperations)
            .Any(op => op is SqlOperation sql && Ops.Mentions(sql.Sql, "RENAME"));

        (MigrationOperation Backfill, Loss Loss) worst = migration.UpOperations
            .Where(op => Ops.IsBackfill(op, ctx.Provider))
            .Select(backfill => (Backfill: backfill, Loss: migration.DownOperations
                .Where(op => Ops.IsDestructive(op, ctx.Provider))
                .Select(down => renamesInSql ? Loss.Possible : LossOf(backfill, down, migration))
                .DefaultIfEmpty(Loss.None)
                .Max()))
            .OrderByDescending(pair => pair.Loss)
            .FirstOrDefault();
        if (worst.Loss == Loss.None)
            yield break;

        yield return new Diagnostic(
            Id,
            worst.Loss == Loss.Certain ? Severity.Warning : Severity.Info,
            migration.Id,
            worst.Loss == Loss.Certain
                ? "Up backfills data but Down drops/deletes it; rolling this migration back would irreversibly lose the backfilled data."
                : "Up changes data and Down drops or deletes data. MigrationGuard does not parse SQL, so it cannot tell whether " +
                  "rolling this migration back loses what Up wrote; check it.",
            "Make Down preserve data, or accept that this migration is not safely reversible and document it.",
            RuleDocs.Link(Id),
            migration.LocationOf(worst.Backfill));
    }

    private static Loss LossOf(MigrationOperation backfill, MigrationOperation down, MigrationInfo migration)
    {
        MigrationOperation[] between =
        [
            .. migration.UpOperations.SkipWhile(op => !ReferenceEquals(op, backfill)).Skip(1),
            .. migration.DownOperations.TakeWhile(op => !ReferenceEquals(op, down)),
        ];
        if (down is SqlOperation text)
        {
            return backfill is SqlOperation || MentionsName(text.Sql, NameAfter(between, Ops.QualifiedTableOf(backfill)!.Value))
                ? Loss.Possible
                : Loss.None;
        }

        string? column = (down as DropColumnOperation)?.Name;
        if (NameBefore(between, Ops.QualifiedTableOf(down)!.Value, column) is not { } destroyed)
            return Loss.None;

        IEnumerable<MigrationOperation> earlier = migration.UpOperations.TakeWhile(op => !ReferenceEquals(op, backfill));
        AddColumnOperation? added = destroyed.Column is null ? null : earlier.OfType<AddColumnOperation>()
            .LastOrDefault(add => add.Name == destroyed.Column && Ops.MayBeSameTable((add.Schema, add.Table), destroyed.Table));

        if (backfill is SqlOperation sql)
        {
            if (!MentionsName(sql.Sql, destroyed.Table.Name) || !MentionsName(sql.Sql, destroyed.Column))
                return Loss.None;

            // Only an UPDATE that fills the new column has a reason to name it. A Down that names it can copy it back first.
            return added is not null && !migration.DownOperations.OfType<SqlOperation>().Any(op => MentionsName(op.Sql, column))
                ? Loss.Certain
                : Loss.Possible;
        }

        var update = (UpdateDataOperation)backfill;
        if (!Ops.MayBeSameTable((update.Schema, update.Table), destroyed.Table))
            return Loss.None;
        if (down is DeleteDataOperation delete)
            return DeletesUpdatedRow(delete, update);

        return destroyed.Column is null || (WritesTo(update, destroyed.Column) && !KeepsInitialValue(update, added))
            ? Loss.Certain
            : Loss.None;
    }

    private static bool WritesTo(UpdateDataOperation update, string column) => update.Columns?.Contains(column) != false;

    /// <summary>True when the update writes only what the new column holds anyway, as the seed data of a model does.</summary>
    private static bool KeepsInitialValue(UpdateDataOperation update, AddColumnOperation? added)
    {
        if (added is null || update.Columns is null || update.Values is not { } values)
            return false;

        int column = Array.IndexOf(update.Columns, added.Name);
        return Enumerable.Range(0, values.GetLength(0))
            .All(row => values[row, column] is not { } value || value.Equals(added.DefaultValue));
    }

    private static Loss DeletesUpdatedRow(DeleteDataOperation delete, UpdateDataOperation update)
    {
        if (delete.KeyColumns is null || update.KeyColumns is null || !delete.KeyColumns.SequenceEqual(update.KeyColumns))
            return Loss.Possible;

        return KeysOf(delete.KeyValues).Any(deleted => KeysOf(update.KeyValues).Any(updated => updated.SequenceEqual(deleted)))
            ? Loss.Certain
            : Loss.None;

        static IEnumerable<object?[]> KeysOf(object?[,] values) =>
            Enumerable.Range(0, values.GetLength(0))
                .Select(row => Enumerable.Range(0, values.GetLength(1)).Select(column => values[row, column]).ToArray());
    }

    /// <summary>What a table, and a column in it, was called before the operations, or null when it did not exist yet.</summary>
    private static ((string? Schema, string? Name) Table, string? Column)? NameBefore(
        MigrationOperation[] operations, (string? Schema, string? Name) table, string? column)
    {
        foreach (MigrationOperation op in Enumerable.Reverse(operations))
        {
            switch (op)
            {
                case RenameTableOperation rename when Ops.MayBeSameTable(Ops.NewNameOf(rename), table):
                    table = (rename.Schema, rename.Name);
                    break;
                case RenameTableOperation rename when Ops.MayBeSameTable((rename.Schema, rename.Name), table):
                    return null;
                case RenameColumnOperation rename when column is not null && Ops.MayBeSameTable((rename.Schema, rename.Table), table):
                    if (rename.NewName == column)
                        column = rename.Name;
                    else if (rename.Name == column)
                        return null;
                    break;
            }
        }

        return (table, column);
    }

    /// <summary>What a table is called after the operations.</summary>
    private static string? NameAfter(MigrationOperation[] operations, (string? Schema, string? Name) table) =>
        operations.OfType<RenameTableOperation>().Aggregate(
            table, (name, rename) => Ops.MayBeSameTable((rename.Schema, rename.Name), name) ? Ops.NewNameOf(rename) : name).Name;

    /// <summary>Without a name there is nothing to rule out.</summary>
    private static bool MentionsName(string sql, string? name) => name is null || Ops.MentionsName(sql, name);
}
