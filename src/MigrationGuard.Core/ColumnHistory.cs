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
    /// parsed (SPEC §8), so any that can change the schema makes every column unknown. So does a migration without
    /// operations: that is how one that is not read arrives, and only the empty ones are the price.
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
            tables.TryGetValue((schema, table), out Dictionary<string, ColumnDefinition>? columns)
                ? columns
                : tables[(schema, table)] = new Dictionary<string, ColumnDefinition>(StringComparer.Ordinal);

        void Apply(MigrationOperation operation, MigrationInfo migration)
        {
            switch (operation)
            {
                case CreateTableOperation create:
                    tables[(create.Schema, create.Name)] = create.Columns.ToDictionary(
                        column => column.Name, column => new ColumnDefinition(column, migration), StringComparer.Ordinal);
                    break;
                case DropTableOperation drop:
                    tables.Remove((drop.Schema, drop.Name));
                    break;
                case RenameTableOperation rename:
                    tables.Remove((rename.Schema, rename.Name), out Dictionary<string, ColumnDefinition>? moved);
                    tables[Ops.NewNameOf(rename)] = moved ?? [];
                    break;
                case AddColumnOperation or AlterColumnOperation:
                    var column = (ColumnOperation)operation;
                    ColumnsOf(column.Schema, column.Table)[column.Name] = new ColumnDefinition(column, migration);
                    break;
                case DropColumnOperation drop:
                    ColumnsOf(drop.Schema, drop.Table).Remove(drop.Name);
                    break;
                case RenameColumnOperation rename:
                    Dictionary<string, ColumnDefinition> columns = ColumnsOf(rename.Schema, rename.Table);
                    columns.Remove(rename.NewName);
                    if (columns.Remove(rename.Name, out ColumnDefinition? renamed))
                        columns[rename.NewName] = renamed;
                    break;
                case SqlOperation sql when CanChangeSchema(sql):
                    tables.Clear();
                    break;
            }
        }
    }

    /// <summary>
    /// The store type of the column after the operation, or null when nothing names it. The model of the migration
    /// describes the state after its last operation, so it counts only when nothing touches the column in between.
    /// </summary>
    public static string? NamedTypeOf(ColumnDefinition definition)
    {
        (ColumnOperation column, MigrationInfo migration) = definition;
        return column.ColumnType ?? (IsLastChangeOf(column, migration) ? migration.TypeInTargetModel(column.Schema, column.Table, column.Name) : null);
    }

    private static bool IsLastChangeOf(ColumnOperation column, MigrationInfo migration)
    {
        return !migration.UpOperations
            .SkipWhile(operation => operation != column && (operation as CreateTableOperation)?.Columns.Contains(column) != true)
            .Skip(1)
            .Any(operation => operation switch
            {
                AlterColumnOperation later => IsSameTable(later.Schema, later.Table) && later.Name == column.Name,
                DropColumnOperation drop => IsSameTable(drop.Schema, drop.Table) && drop.Name == column.Name,
                RenameColumnOperation rename =>
                    IsSameTable(rename.Schema, rename.Table) && (rename.Name == column.Name || rename.NewName == column.Name),
                RenameTableOperation rename =>
                    IsSameTable(rename.Schema, rename.Name) || Ops.NewNameOf(rename) == (column.Schema, column.Table),
                DropTableOperation drop => IsSameTable(drop.Schema, drop.Name),
                SqlOperation sql => CanChangeSchema(sql),
                _ => false,
            });

        bool IsSameTable(string? schema, string table) => (schema, table) == (column.Schema, column.Table);
    }

    /// <summary>A procedure can do anything, too.</summary>
    [GeneratedRegex(@"\b(ALTER|CREATE|DROP|RENAME|sp_rename|EXEC|EXECUTE|CALL|DO|INTO)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SchemaChange();

    private static bool CanChangeSchema(SqlOperation sql) => SchemaChange().IsMatch(sql.Sql ?? "");
}
