using Microsoft.EntityFrameworkCore.Migrations.Operations;
using MigrationGuard.Core;

namespace MigrationGuard.Core.Tests.Support;

/// <summary>Terse factories for hand-building operations, migrations and contexts in unit tests.</summary>
internal static class Build
{
    public static MigrationInfo Migration(
        string id,
        MigrationOperation[] up,
        MigrationOperation[]? down = null,
        params SafeToRunSuppression[] suppressions) =>
        new(id, up, down ?? Array.Empty<MigrationOperation>(), suppressions);

    public static AnalysisContext PostgreSql(int version = 16, params string[] largeTables) =>
        new(DbProvider.PostgreSql(version), largeTables);

    public static AnalysisContext SqlServer(int version = 2022, params string[] largeTables) =>
        new(DbProvider.SqlServer(version), largeTables);

    public static AnalysisContext MySql(int version = 8, params string[] largeTables) =>
        new(DbProvider.MySql(version), largeTables);

    public static AnalysisContext UnknownProvider() => new(DbProvider.Unknown());

    // Operation factories -------------------------------------------------

    public static DropColumnOperation DropColumn(string table, string name) =>
        new() { Table = table, Name = name };

    public static DropTableOperation DropTable(string name) =>
        new() { Name = name };

    public static RenameColumnOperation RenameColumn(string table, string name, string newName) =>
        new() { Table = table, Name = name, NewName = newName };

    public static RenameTableOperation RenameTable(string name, string newName) =>
        new() { Name = name, NewName = newName };

    public static DropIndexOperation DropIndex(string table, string name) =>
        new() { Table = table, Name = name };

    public static CreateIndexOperation CreateIndex(string table, string name, params string[] columns) =>
        new() { Table = table, Name = name, Columns = columns.Length == 0 ? ["Col"] : columns };

    public static T Annotated<T>(T operation, string annotation, object? value) where T : MigrationOperation
    {
        operation.AddAnnotation(annotation, value);
        return operation;
    }

    public static CreateTableOperation CreateTable(string name, params AddColumnOperation[] columns)
    {
        var op = new CreateTableOperation { Name = name };
        foreach (AddColumnOperation column in columns)
            op.Columns.Add(column);
        return op;
    }

    public static AddColumnOperation AddColumn(string table, string name) =>
        new() { Table = table, Name = name, ClrType = typeof(string), IsNullable = true };

    public static AddColumnOperation AddNotNullColumnWithDefault(
        string table, string name, object? constant = null, string? sqlDefault = null) =>
        new()
        {
            Table = table,
            Name = name,
            ClrType = typeof(int),
            IsNullable = false,
            DefaultValue = constant,
            DefaultValueSql = sqlDefault,
        };

    public static AlterColumnOperation SetNotNull(string table, string name) =>
        new()
        {
            Table = table,
            Name = name,
            ClrType = typeof(string),
            IsNullable = false,
            OldColumn = new AddColumnOperation { Table = table, Name = name, ClrType = typeof(string), IsNullable = true },
        };

    public static AlterColumnOperation AlterColumnType(
        string table, string name, Type oldClr, Type newClr, string? oldType = null, string? newType = null) =>
        new()
        {
            Table = table,
            Name = name,
            ClrType = newClr,
            ColumnType = newType,
            IsNullable = false,
            OldColumn = new AddColumnOperation { Table = table, Name = name, ClrType = oldClr, ColumnType = oldType, IsNullable = false },
        };

    public static AddForeignKeyOperation AddForeignKey(string table, string name, string principalTable = "Customers") =>
        new() { Table = table, Name = name, PrincipalTable = principalTable };

    /// <param name="efCoreMajor">The EF Core the migration was compiled against; null when unknown.</param>
    public static MigrationInfo MigrationOnEfCore(int? efCoreMajor, string id, params MigrationOperation[] up) =>
        new(id, up, [], efCoreVersion: efCoreMajor is { } major ? new Version(major, 0, 0, 0) : null);

    public static UpdateDataOperation UpdateData(string table) => new() { Table = table };

    public static DeleteDataOperation DeleteData(string table) => new() { Table = table };

    public static SqlOperation Sql(string sql, bool suppressTransaction = false) =>
        new() { Sql = sql, SuppressTransaction = suppressTransaction };

    public static AddCheckConstraintOperation AddCheckConstraint(string table, string name) =>
        new() { Table = table, Name = name, Sql = "\"Qty\" >= 0" };

    public static AddUniqueConstraintOperation AddUniqueConstraint(string table, string name) =>
        new() { Table = table, Name = name, Columns = ["Code"] };

    public static AddColumnOperation GeneratedColumn(string table, string name, bool stored) =>
        new()
        {
            Table = table,
            Name = name,
            ClrType = typeof(decimal),
            ComputedColumnSql = "\"Total\" * 1.23",
            IsStored = stored,
        };

    public static AddColumnOperation IdentityColumn(string table, string name, string strategy = "IdentityByDefaultColumn") =>
        Annotated(new AddColumnOperation { Table = table, Name = name, ClrType = typeof(int) }, "Npgsql:ValueGenerationStrategy", strategy);

    public static AddColumnOperation MySqlIdentityColumn(string table, string name, string strategy = "IdentityColumn") =>
        Annotated(new AddColumnOperation { Table = table, Name = name, ClrType = typeof(int) }, "MySql:ValueGenerationStrategy", strategy);

    /// <summary>The same column from a migration made with Oracle's provider.</summary>
    public static AddColumnOperation OracleMySqlIdentityColumn(string table, string name) =>
        Annotated(
            new AddColumnOperation { Table = table, Name = name, ClrType = typeof(int) }, "MySQL:ValueGenerationStrategy", "IdentityColumn");

    public static AddColumnOperation ColumnOfType(string table, string name, string columnType) =>
        new() { Table = table, Name = name, ClrType = typeof(string), ColumnType = columnType, IsNullable = true };

    public static CreateIndexOperation IndexOver(string table, string name, bool unique, params string[] columns) =>
        new() { Table = table, Name = name, IsUnique = unique, Columns = columns };
}
