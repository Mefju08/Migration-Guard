using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace MigrationGuard.Core;

/// <summary>Small, shared predicates over migration operations used by several rules. Text checks are
/// deliberately naive <c>Contains</c> scans (SPEC §8: no SQL parsing anywhere).</summary>
internal static class Ops
{
    public static string? TableOf(MigrationOperation op) => op switch
    {
        AddColumnOperation o => o.Table,
        DropColumnOperation o => o.Table,
        AlterColumnOperation o => o.Table,
        RenameColumnOperation o => o.Table,
        CreateIndexOperation o => o.Table,
        DropIndexOperation o => o.Table,
        AddForeignKeyOperation o => o.Table,
        DropForeignKeyOperation o => o.Table,
        AddPrimaryKeyOperation o => o.Table,
        DropPrimaryKeyOperation o => o.Table,
        AddUniqueConstraintOperation o => o.Table,
        DropUniqueConstraintOperation o => o.Table,
        AddCheckConstraintOperation o => o.Table,
        DropCheckConstraintOperation o => o.Table,
        UpdateDataOperation o => o.Table,
        DeleteDataOperation o => o.Table,
        InsertDataOperation o => o.Table,
        CreateTableOperation o => o.Name,
        DropTableOperation o => o.Name,
        RenameTableOperation o => o.Name,
        _ => null,
    };

    public static bool IsSchemaChange(MigrationOperation op) =>
        op is AddColumnOperation or DropColumnOperation or AlterColumnOperation
           or RenameColumnOperation or RenameTableOperation or CreateTableOperation
           or DropTableOperation or CreateIndexOperation or DropIndexOperation
           or AddForeignKeyOperation or DropForeignKeyOperation or AddPrimaryKeyOperation
           or DropPrimaryKeyOperation or AddUniqueConstraintOperation or DropUniqueConstraintOperation
           or AddCheckConstraintOperation or DropCheckConstraintOperation;

    public static bool IsUpdateOrDelete(MigrationOperation op) =>
        op is UpdateDataOperation or DeleteDataOperation
        || (op is SqlOperation sql && (Mentions(sql.Sql, "UPDATE") || Mentions(sql.Sql, "DELETE")));

    public static bool IsBackfill(MigrationOperation op) =>
        op is UpdateDataOperation
        || (op is SqlOperation sql && Mentions(sql.Sql, "UPDATE"));

    public static bool MentionsLockTimeout(string? sql) => Mentions(sql, "lock_timeout");

    public static bool LooksLikeCreateIndexWithoutConcurrently(string? sql) =>
        Mentions(sql, "CREATE INDEX") && !Mentions(sql, "CONCURRENTLY");

    public static bool Mentions(string? text, string keyword) =>
        text is not null && text.Contains(keyword, StringComparison.OrdinalIgnoreCase);
}
