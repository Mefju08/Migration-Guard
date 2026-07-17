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
        || (op is SqlOperation sql && (StartsStatement(sql.Sql, "UPDATE") || StartsStatement(sql.Sql, "DELETE")));

    public static bool IsBackfill(MigrationOperation op) =>
        op is UpdateDataOperation
        || (op is SqlOperation sql && StartsStatement(sql.Sql, "UPDATE"));

    /// <summary>
    /// True when any <c>;</c>-separated statement in <paramref name="sql"/> begins with
    /// <paramref name="keyword"/>. Still a naive scan rather than a parser (SPEC §8), but anchoring at
    /// a statement start avoids matching the keyword inside DDL — "ON DELETE CASCADE", "AFTER UPDATE".
    /// A statement preceded by a comment is not recognized; that is an accepted false negative.
    /// </summary>
    public static bool StartsStatement(string? sql, string keyword)
    {
        if (sql is null)
            return false;

        foreach (string statement in sql.Split(';'))
        {
            string trimmed = statement.TrimStart();
            if (trimmed.StartsWith(keyword, StringComparison.OrdinalIgnoreCase)
                && (trimmed.Length == keyword.Length || char.IsWhiteSpace(trimmed[keyword.Length])))
                return true;
        }

        return false;
    }

    public static bool MentionsLockTimeout(string? sql) => Mentions(sql, "lock_timeout");

    public static bool LooksLikeCreateIndexWithoutConcurrently(string? sql) =>
        Mentions(sql, "CREATE INDEX") && !Mentions(sql, "CONCURRENTLY");

    public static bool Mentions(string? text, string keyword) =>
        text is not null && text.Contains(keyword, StringComparison.OrdinalIgnoreCase);
}
