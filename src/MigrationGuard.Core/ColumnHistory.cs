using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace MigrationGuard.Core;

/// <summary>The last operation that said what a column is like.</summary>
/// <param name="Column">The column of a <see cref="CreateTableOperation"/>, or the operation that added or altered it.</param>
/// <param name="Migration">The migration it is in.</param>
internal sealed record ColumnDefinition(ColumnOperation Column, MigrationInfo Migration);

/// <summary>
/// What the operations before a change say about the column. The old values in the change itself come from the model it was
/// scaffolded from, which can lag behind the database after a merge, or are missing when it was written by hand.
/// </summary>
internal static partial class ColumnHistory
{
    /// <summary>
    /// The state of every altered column right before the change; a column without an entry is unknown. Raw SQL is not
    /// parsed (SPEC §8), so any that can change the schema makes every column unknown. So does an operation that is not
    /// one of EF Core's, because only its SQL generator knows what it runs, and a migration without operations: that is
    /// how one that cannot be read arrives, and only the empty ones are the price.
    /// </summary>
    /// <param name="migrations">In the order they are deployed.</param>
    public static IReadOnlyDictionary<MigrationOperation, ColumnDefinition> Read(IEnumerable<MigrationInfo> migrations)
    {
        var before = new Dictionary<MigrationOperation, ColumnDefinition>(ReferenceEqualityComparer.Instance);
        var tables = new Dictionary<(string? Schema, string Name), Dictionary<string, ColumnDefinition>>();
        foreach (MigrationInfo migration in migrations)
        {
            if (migration.UpOperations.Count == 0)
                tables.Clear();

            foreach (MigrationOperation operation in migration.UpOperations)
            {
                if (operation is AlterColumnOperation alter && ColumnsOf(alter.Schema, alter.Table).TryGetValue(alter.Name, out ColumnDefinition? known))
                    before[alter] = known;
                Apply(operation, migration);
            }
        }

        return before;

        Dictionary<string, ColumnDefinition> ColumnsOf(string? schema, string table) =>
            tables.TryGetValue((schema, table), out Dictionary<string, ColumnDefinition>? columns) ? columns : [];

        // An operation can leave the schema out, and then the table is in the default one, whose name the migration does not
        // show. It can also write a name in another case, which only some databases tell apart. So what is known of a table
        // that may be the same one is out of date after the change.
        void Change((string? Schema, string Name) table, Dictionary<string, ColumnDefinition> columns)
        {
            foreach ((string? Schema, string Name) same in tables.Keys.Where(key => MayBeSame(key, table)).ToArray())
                tables.Remove(same);
            tables[table] = columns;
        }

        static bool MayBeSame((string? Schema, string Name) first, (string? Schema, string Name) second) =>
            IsSameName(first.Name, second.Name) && (first.Schema is null || second.Schema is null || IsSameName(first.Schema, second.Schema));

        static bool IsSameName(string first, string second) => string.Equals(first, second, StringComparison.OrdinalIgnoreCase);

        static void Forget(Dictionary<string, ColumnDefinition> columns, string name)
        {
            foreach (string same in columns.Keys.Where(key => IsSameName(key, name)).ToArray())
                columns.Remove(same);
        }

        void Apply(MigrationOperation operation, MigrationInfo migration)
        {
            if (operation.GetType().Assembly != typeof(MigrationOperation).Assembly)
            {
                tables.Clear();
                return;
            }

            Dictionary<string, ColumnDefinition> columns;
            switch (operation)
            {
                case CreateTableOperation create:
                    columns = [];
                    foreach (AddColumnOperation created in create.Columns)
                        columns[created.Name] = new ColumnDefinition(created, migration);
                    Change((create.Schema, create.Name), columns);
                    break;
                case DropTableOperation drop:
                    Change((drop.Schema, drop.Name), []);
                    break;
                case RenameTableOperation rename:
                    columns = ColumnsOf(rename.Schema, rename.Name);
                    Change((rename.Schema, rename.Name), []);
                    Change(Ops.NewNameOf(rename), columns);
                    break;
                case AddColumnOperation or AlterColumnOperation:
                    var column = (ColumnOperation)operation;
                    columns = ColumnsOf(column.Schema, column.Table);
                    Forget(columns, column.Name);
                    columns[column.Name] = new ColumnDefinition(column, migration);
                    Change((column.Schema, column.Table), columns);
                    break;
                case DropColumnOperation drop:
                    columns = ColumnsOf(drop.Schema, drop.Table);
                    Forget(columns, drop.Name);
                    Change((drop.Schema, drop.Table), columns);
                    break;
                case RenameColumnOperation rename:
                    columns = ColumnsOf(rename.Schema, rename.Table);
                    ColumnDefinition? renamed = columns.GetValueOrDefault(rename.Name);
                    Forget(columns, rename.Name);
                    Forget(columns, rename.NewName);
                    if (renamed is not null)
                        columns[rename.NewName] = renamed;
                    Change((rename.Schema, rename.Table), columns);
                    break;
                case SqlOperation sql when CanChangeSchema(sql):
                    tables.Clear();
                    break;
            }
        }
    }

    /// <summary>The store type of the column after the operation, or null when nothing names it.</summary>
    public static string? NamedTypeOf(ColumnDefinition definition) =>
        definition.Column.ColumnType ?? definition.Migration.TypeInTargetModel(definition.Column);

    /// <summary>A procedure can do anything, too. <c>SELECT INTO</c> only makes a table that does not exist yet.</summary>
    [GeneratedRegex(@"\b(ALTER|CREATE|DROP|RENAME|sp_rename|EXEC|EXECUTE|CALL|DO)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SchemaChange();

    private static bool CanChangeSchema(SqlOperation sql) => SchemaChange().IsMatch(sql.Sql ?? "");
}
