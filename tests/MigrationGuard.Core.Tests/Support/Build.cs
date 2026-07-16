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

    public static CreateIndexOperation CreateIndex(string table, string name, params string[] columns) =>
        new() { Table = table, Name = name, Columns = columns.Length == 0 ? ["Col"] : columns };

    public static AddColumnOperation AddColumn(string table, string name) =>
        new() { Table = table, Name = name, ClrType = typeof(string) };
}
