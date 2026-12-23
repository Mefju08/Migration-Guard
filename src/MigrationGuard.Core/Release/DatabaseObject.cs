using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace MigrationGuard.Core.Release;

/// <summary>
/// A table, or one of its columns, under the name it has at some point of the migration history. Names are compared
/// ignoring case, and a missing schema fits every schema: operations written by hand often leave it out, and taking two
/// objects for one costs a false alarm, while missing the right one would hide a breaking change.
/// </summary>
internal readonly record struct DatabaseObject(string? Schema, string Table, string? Column)
{
    /// <summary>The object that the operation takes away from a running version; null for any other operation.</summary>
    public static DatabaseObject? TakenAwayBy(MigrationOperation operation) => operation switch
    {
        DropColumnOperation drop => new DatabaseObject(drop.Schema, drop.Table, drop.Name),
        RenameColumnOperation rename => new DatabaseObject(rename.Schema, rename.Table, rename.Name),
        DropTableOperation drop => new DatabaseObject(drop.Schema, drop.Name, null),
        RenameTableOperation rename => new DatabaseObject(rename.Schema, rename.Name, null),
        _ => null,
    };

    /// <summary>
    /// The names the object may have had before the operation. The own name stays among them when the operation may be
    /// about another object with a similar name.
    /// </summary>
    /// <param name="isCreated">The operation creates the object, or one that may be it.</param>
    public IEnumerable<DatabaseObject> Before(MigrationOperation operation, out bool isCreated)
    {
        (DatabaseObject After, DatabaseObject? Before)? change = operation switch
        {
            RenameColumnOperation rename when Column is not null =>
                (new DatabaseObject(rename.Schema, rename.Table, rename.NewName), this with { Column = rename.Name }),
            RenameTableOperation rename =>
                (new DatabaseObject(rename.NewSchema, rename.NewName ?? rename.Name, Column),
                    this with { Schema = rename.Schema, Table = rename.Name }),
            AddColumnOperation add when Column is not null => (new DatabaseObject(add.Schema, add.Table, add.Name), null),
            CreateTableOperation create => (new DatabaseObject(create.Schema, create.Name, Column), null),
            _ => null,
        };
        isCreated = false;
        if (change is not var (after, before) || !MayBe(after))
            return [this];

        isCreated = before is null;
        DatabaseObject[] earlier = before is { } name ? [name] : [];
        return this == after ? earlier : [.. earlier, this];
    }

    /// <summary>The name of the object after the operation; null when the operation drops it.</summary>
    public DatabaseObject? After(MigrationOperation operation) => operation switch
    {
        DropColumnOperation drop when MayBe(new DatabaseObject(drop.Schema, drop.Table, drop.Name)) => null,
        DropTableOperation drop when MayBe(new DatabaseObject(drop.Schema, drop.Name, Column)) => null,
        RenameColumnOperation rename when MayBe(new DatabaseObject(rename.Schema, rename.Table, rename.Name)) =>
            this with { Column = rename.NewName },
        RenameTableOperation rename when MayBe(new DatabaseObject(rename.Schema, rename.Name, Column)) =>
            this with { Schema = rename.NewSchema, Table = rename.NewName ?? rename.Name },
        _ => this,
    };

    public bool MayBe(DatabaseObject other) =>
        (Schema is null || other.Schema is null || IsSame(Schema, other.Schema)) && IsSame(Table, other.Table) && IsSame(Column, other.Column);

    /// <summary>The names of the object in the model and in the code: column and properties, or table and entities. None
    /// when the model does not map it.</summary>
    public IReadOnlyList<string> FindNames(IReadOnlyList<ModelTable> model)
    {
        List<string> names = [];
        foreach (ModelTable table in model)
        {
            if (Column is null)
            {
                if (MayBe(new DatabaseObject(table.Schema, table.Name, null)))
                    names.AddRange([table.Name, .. table.Entities]);
                continue;
            }

            foreach (ModelColumn column in table.Columns)
            {
                if (MayBe(new DatabaseObject(table.Schema, table.Name, column.Name)))
                    names.AddRange([column.Name, .. column.Properties]);
            }
        }

        return names;
    }

    public override string ToString() => Column is null ? $"table \"{Table}\"" : $"column \"{Column}\" of \"{Table}\"";

    private static bool IsSame(string? left, string? right) => string.Equals(left, right, StringComparison.OrdinalIgnoreCase);
}
