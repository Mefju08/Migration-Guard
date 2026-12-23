using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace MigrationGuard.Core.Release;

/// <summary>
/// Finds the required columns that a judged migration takes out of the model and leaves in the database (MC0019). It works
/// on plain data, so the caller decides where models and migrations come from. Building a model takes long in a large
/// project, and an old migration may need what is no longer there, so both are read only when a column asks for it.
/// </summary>
/// <param name="migrationIds">All migrations.</param>
/// <param name="judged">Those to be reported, with their operations.</param>
/// <param name="readSnapshot">The current model. Throws when it cannot be read.</param>
/// <param name="readModel">Model of a migration. Throws when it cannot be read.</param>
/// <param name="readMigration">Operations of a migration that is not judged. Throws when they cannot be read.</param>
internal sealed class LeftBehindFinder(
    ProviderProfile provider,
    IEnumerable<string> migrationIds,
    IReadOnlyList<MigrationInfo> judged,
    Func<IReadOnlyList<ModelTable>> readSnapshot,
    Func<string, IReadOnlyList<ModelTable>> readModel,
    Func<string, MigrationInfo> readMigration)
{
    private const string Rule = RuleIds.MC0019;

    private readonly string[] _ids = [.. migrationIds.Order(StringComparer.Ordinal)];
    private readonly HashSet<string> _judgedIds = [.. judged.Select(migration => migration.Id)];
    private readonly Dictionary<string, MigrationInfo> _migrations =
        judged.DistinctBy(migration => migration.Id).ToDictionary(migration => migration.Id, StringComparer.Ordinal);
    private readonly Dictionary<string, IReadOnlyList<ModelTable>> _models = new(StringComparer.Ordinal);

    public ColumnsLeftBehind Find()
    {
        if (judged.Count == 0)
            return new ColumnsLeftBehind([], []);

        IReadOnlyList<ModelTable> snapshot;
        List<(DatabaseObject Column, int Migration, int Operation)> required;
        try
        {
            snapshot = Read("the model snapshot", readSnapshot);
            required = FindRequired();
        }
        catch (UnreadableException ex)
        {
            return new ColumnsLeftBehind([], [$"{Rule} did not run: {ex.Message}."]);
        }

        var columns = new List<ColumnLeftBehind>();
        var notes = new List<string>();
        var seen = new HashSet<(string MigrationId, string Table, string Column)>();
        foreach ((DatabaseObject column, int migration, int operation) in required.Where(item => !IsMapped(item.Column, snapshot)))
        {
            string known = $"column \"{column.Column}\" of \"{column.Table}\"";
            try
            {
                // No longer in the database, still used under its new name, or in a table that gets no new rows.
                if (FollowToTheEnd(column, migration, operation) is not { } last
                    || IsMapped(last, snapshot)
                    || !IsMapped(last with { Column = null }, snapshot))
                    continue;

                if (FindWhereItLeftTheModel(last) is not { } left || !_judgedIds.Contains(left.MigrationId) || !seen.Add(left))
                    continue;

                known = $"column \"{left.Column}\" of \"{left.Table}\", which {left.MigrationId} no longer maps";
                Definition definition = FindDefinition(last);
                if (definition.HasValue)
                    continue;
                if (definition.Doubt is not null)
                    throw new UnreadableException(definition.Doubt);

                columns.Add(new ColumnLeftBehind(
                    left.MigrationId, left.Table, left.Column, definition.IsNullable ? definition.Operation : null));
            }
            catch (UnreadableException ex)
            {
                notes.Add($"{Rule} could not judge {known}: {ex.Message}. Check that the database has a default for it.");
            }
        }

        return new ColumnsLeftBehind(columns, notes);
    }

    /// <summary>The columns that are required before a judged migration or that one makes required, and what runs next.</summary>
    private List<(DatabaseObject Column, int Migration, int Operation)> FindRequired()
    {
        var required = new List<(DatabaseObject, int, int)>();
        for (int i = 0; i < _ids.Length; i++)
        {
            if (!_judgedIds.Contains(_ids[i]))
                continue;

            if (i > 0 && !_judgedIds.Contains(_ids[i - 1]))
                required.AddRange(
                    from table in ModelOf(_ids[i - 1])
                    from column in table.Columns
                    where column.IsRequired
                    select (new DatabaseObject(table.Schema, table.Name, column.Name), i, 0));

            IReadOnlyList<MigrationOperation> operations = _migrations[_ids[i]].UpOperations;
            for (int j = 0; j < operations.Count; j++)
                required.AddRange(
                    from column in DefinedBy(operations[j])
                    where !column.IsNullable
                    select (NameOf(column, operations[j]), i, j + 1));
        }

        return required;
    }

    /// <summary>The name of the column after the last migration; null when it is dropped before.</summary>
    private DatabaseObject? FollowToTheEnd(DatabaseObject column, int migration, int operation)
    {
        DatabaseObject? name = column;
        for (int i = migration; i < _ids.Length; i++, operation = 0)
        {
            foreach (MigrationOperation next in OperationsOf(_ids[i]).Skip(operation))
            {
                name = name?.After(next);
                if (name is null)
                    return null;
            }
        }

        return name;
    }

    /// <summary>
    /// The last migration whose model does not have the column although the model before does, provided that the column was
    /// required there. After a merge the model of the other branch does not have it either, but a later one has it again.
    /// </summary>
    private (string MigrationId, string Table, string Column)? FindWhereItLeftTheModel(DatabaseObject last)
    {
        int firstJudged = Array.FindIndex(_ids, _judgedIds.Contains);
        int lastJudged = Array.FindLastIndex(_ids, _judgedIds.Contains);
        HashSet<DatabaseObject> names = [last];
        bool isMappedLater = true;
        for (int i = _ids.Length - 1; i >= 0 && names.Count > 0; i--)
        {
            // Only a judged migration can be the answer, so neither a later model nor an earlier one matters.
            if (i > lastJudged)
            {
                names = Undo(_ids[i], names);
                continue;
            }

            if (i + 1 < firstJudged)
                return null;

            (ModelTable Table, ModelColumn Column)[] mapped =
            [
                .. from table in ModelOf(_ids[i])
                   from column in table.Columns
                   where names.Any(name => name.MayBe(new DatabaseObject(table.Schema, table.Name, column.Name)))
                   select (table, column),
            ];
            if (mapped.Length > 0 && !isMappedLater)
                return mapped.FirstOrDefault(item => item.Column.IsRequired) is ({ } found, { } name)
                    ? (_ids[i + 1], found.Name, name.Name)
                    : null;

            isMappedLater = mapped.Length > 0;
            names = Undo(_ids[i], names);
        }

        return null;
    }

    private Definition FindDefinition(DatabaseObject last)
    {
        HashSet<DatabaseObject> names = [last];
        Definition? kept = null;
        string? doubt = null;
        for (int i = _ids.Length - 1; i >= 0; i--)
        {
            foreach (MigrationOperation operation in OperationsOf(_ids[i]).Reverse())
            {
                doubt ??= DoubtAbout(operation, _ids[i], names);
                ColumnOperation? column = DefinedBy(operation)
                    .FirstOrDefault(column => names.Any(name => name.MayBe(NameOf(column, operation))));
                if (column is not null)
                {
                    bool hasValue = HasValue(column);
                    Definition definition = kept ?? new Definition(operation, column.IsNullable, hasValue, doubt);
                    if (hasValue)
                        return definition with { HasValue = true };
                    if (!provider.AlterColumnCanKeepDefault || operation is not AlterColumnOperation alter || HasValue(alter.OldColumn))
                        return definition;
                    kept = definition;
                }

                names = Undo(operation, names);
            }
        }

        return new Definition(null, false, false, doubt ?? "no migration creates it");
    }

    private static string? DoubtAbout(MigrationOperation operation, string id, HashSet<DatabaseObject> names) => operation switch
    {
        SqlOperation sql when RawSqlSearch.MayLeaveUseOf(sql, [.. names.Select(name => name.Column!)]) => $"the raw SQL of {id} mentions it",
        // What such an operation runs is known only to the project or package that defines it.
        _ when operation.GetType().Assembly != typeof(MigrationOperation).Assembly => $"{operation.GetType().Name} in {id} may have changed it",
        _ => null,
    };

    /// <summary>The database fills the column when an INSERT does not name it.</summary>
    private bool HasValue(ColumnOperation column) =>
        column.DefaultValue is not null
        || column.DefaultValueSql is not null
        || column.ComputedColumnSql is not null
        || column.IsRowVersion
        || provider.IsIdentityColumn(column)
        || (!column.IsNullable && provider.HasImplicitDefault(column.ColumnType));

    private static IEnumerable<ColumnOperation> DefinedBy(MigrationOperation operation) => operation switch
    {
        AddColumnOperation add => [add],
        AlterColumnOperation alter => [alter],
        CreateTableOperation create => create.Columns,
        _ => [],
    };

    /// <summary>A column inside CreateTable can leave out the table.</summary>
    private static DatabaseObject NameOf(ColumnOperation column, MigrationOperation operation) => operation is CreateTableOperation create
        ? new DatabaseObject(create.Schema, create.Name, column.Name)
        : new DatabaseObject(column.Schema, column.Table, column.Name);

    private HashSet<DatabaseObject> Undo(string id, HashSet<DatabaseObject> names) =>
        OperationsOf(id).Reverse().Aggregate(names, (later, operation) => Undo(operation, later));

    private static HashSet<DatabaseObject> Undo(MigrationOperation operation, HashSet<DatabaseObject> names) =>
        [.. names.SelectMany(name => name.Before(operation, out _))];

    private static bool IsMapped(DatabaseObject name, IReadOnlyList<ModelTable> model) => name.FindNames(model).Count > 0;

    private IReadOnlyList<ModelTable> ModelOf(string id)
    {
        if (!_models.TryGetValue(id, out IReadOnlyList<ModelTable>? model))
            _models.Add(id, model = Read($"the model of {id}", () => readModel(id)));
        return model;
    }

    private IReadOnlyList<MigrationOperation> OperationsOf(string id)
    {
        if (!_migrations.TryGetValue(id, out MigrationInfo? migration))
            _migrations.Add(id, migration = Read($"the migration {id}", () => readMigration(id)));
        return migration.UpOperations;
    }

    private static T Read<T>(string what, Func<T> read)
    {
        try
        {
            return read();
        }
        catch (Exception ex)
        {
            throw new UnreadableException($"{what} could not be read: {ex.Message.TrimEnd('.')}");
        }
    }

    /// <param name="Operation">The one that decides whether the column takes <c>NULL</c>.</param>
    /// <param name="HasValue">The database fills the column when an INSERT does not name it.</param>
    /// <param name="Doubt">What may have changed the column since then.</param>
    private sealed record Definition(MigrationOperation? Operation, bool IsNullable, bool HasValue, string? Doubt);

    private sealed class UnreadableException(string message) : Exception(message);
}
