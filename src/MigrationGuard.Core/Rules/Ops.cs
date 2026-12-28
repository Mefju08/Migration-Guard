using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace MigrationGuard.Core;

/// <summary>Small, shared predicates over migration operations used by several rules. Text checks are
/// deliberately naive scans (SPEC §8: no SQL parsing anywhere).</summary>
internal static partial class Ops
{
    public static string? TableOf(MigrationOperation op) => QualifiedTableOf(op)?.Name;

    public static (string? Schema, string? Name)? QualifiedTableOf(MigrationOperation op) => op switch
    {
        AddColumnOperation o => (o.Schema, o.Table),
        DropColumnOperation o => (o.Schema, o.Table),
        AlterColumnOperation o => (o.Schema, o.Table),
        RenameColumnOperation o => (o.Schema, o.Table),
        CreateIndexOperation o => (o.Schema, o.Table),
        DropIndexOperation o => (o.Schema, o.Table),
        AddForeignKeyOperation o => (o.Schema, o.Table),
        DropForeignKeyOperation o => (o.Schema, o.Table),
        AddPrimaryKeyOperation o => (o.Schema, o.Table),
        DropPrimaryKeyOperation o => (o.Schema, o.Table),
        AddUniqueConstraintOperation o => (o.Schema, o.Table),
        DropUniqueConstraintOperation o => (o.Schema, o.Table),
        AddCheckConstraintOperation o => (o.Schema, o.Table),
        DropCheckConstraintOperation o => (o.Schema, o.Table),
        UpdateDataOperation o => (o.Schema, o.Table),
        DeleteDataOperation o => (o.Schema, o.Table),
        InsertDataOperation o => (o.Schema, o.Table),
        CreateTableOperation o => (o.Schema, o.Name),
        DropTableOperation o => (o.Schema, o.Name),
        RenameTableOperation o => (o.Schema, o.Name),
        _ => null,
    };

    public static (string? Schema, string Name) NewNameOf(RenameTableOperation rename) =>
        (rename.NewSchema ?? rename.Schema, rename.NewName ?? rename.Name);

    /// <summary>A table without a schema is in the default one, whose name the migration does not show.</summary>
    public static bool MayBeSameTable((string? Schema, string? Name) first, (string? Schema, string? Name) second) =>
        first.Name == second.Name
        && (first.Schema is null || second.Schema is null || first.Schema == second.Schema);

    /// <summary>The same, and the table of an operation that no rule looks at but that locks the table on SQL Server.</summary>
    public static (string? Schema, string? Name)? LockedTableOf(MigrationOperation op) => op switch
    {
        RenameIndexOperation o => (o.Schema, o.Table),
        AlterTableOperation o => (o.Schema, o.Name),
        _ => QualifiedTableOf(op),
    };

    /// <summary>
    /// The operations a lock can hurt: those on a table that existed before the migration. Nobody uses a table the
    /// migration itself created, unless that table takes the name of an older one: the running application uses that
    /// name. A foreign key locks two tables, so it is left out only when both are new, also when it is part of a
    /// CreateTable. An operation that does not name its table stays in.
    /// </summary>
    public static IEnumerable<MigrationOperation> OnExistingTables(IEnumerable<MigrationOperation> operations) =>
        WithExistingTables(operations).Select(o => o.Operation);

    /// <summary>The same with what makes the operation count: its own table, or the existing parents of its foreign keys.</summary>
    public static IEnumerable<(MigrationOperation Operation, bool OnExistingTable, string[] ExistingParents)> WithExistingTables(
        IEnumerable<MigrationOperation> operations)
    {
        var created = new HashSet<(string? Schema, string? Name)>();
        var replaced = new HashSet<(string? Schema, string? Name)>();
        foreach (MigrationOperation op in operations)
        {
            // Asked first, because dropping or renaming a new table takes its name off the list.
            bool onNewTable = op is CreateTableOperation || (LockedTableOf(op) is { } table && created.Contains(table));
            switch (op)
            {
                case CreateTableOperation create:
                    created.Add((create.Schema, create.Name));
                    break;
                case RenameTableOperation rename:
                    (string? Schema, string? Name) newName = NewNameOf(rename);
                    if (!created.Remove((rename.Schema, rename.Name)))
                        replaced.Add((rename.Schema, rename.Name));
                    else if (!replaced.Contains(newName))
                        created.Add(newName);
                    break;
                case DropTableOperation drop when !created.Remove((drop.Schema, drop.Name)):
                    replaced.Add((drop.Schema, drop.Name));
                    break;
            }

            IEnumerable<AddForeignKeyOperation> keys = op switch
            {
                AddForeignKeyOperation key => [key],
                CreateTableOperation create => create.ForeignKeys,
                _ => [],
            };
            string[] existingParents = [.. keys.Where(HasExistingParent).Select(key => key.PrincipalTable)];
            if (!onNewTable || existingParents.Length > 0)
                yield return (op, !onNewTable, existingParents);
        }

        bool HasExistingParent(AddForeignKeyOperation key) => !created.Contains((key.PrincipalSchema, key.PrincipalTable));
    }

    /// <summary>True when the operation locks a table and the lock stays until the transaction ends. Rows that are inserted
    /// lock only themselves. What raw SQL locks is unknown, except for <see cref="IsAdviceWithoutTableLock"/>; an online
    /// operation keeps the lock it ends with.</summary>
    public static bool KeepsTableLock(MigrationOperation op) => op switch
    {
        SqlOperation sql => !IsAdviceWithoutTableLock(sql, StatementsOf(sql)),
        InsertDataOperation
            or AlterDatabaseOperation or EnsureSchemaOperation or DropSchemaOperation
            or CreateSequenceOperation or AlterSequenceOperation or RenameSequenceOperation or RestartSequenceOperation
            or DropSequenceOperation => false,
        _ => true,
    };

    /// <summary>The first operation of the transaction that keeps others out of an existing table while
    /// <paramref name="onlineWork"/> runs. What follows does not matter: the online work itself lets others in.</summary>
    public static TransactionOperation? LockBefore(MigrationOperation onlineWork, MigrationInfo migration, AnalysisContext ctx)
    {
        TransactionOperation[] before =
            [.. ctx.TransactionOf(migration, onlineWork).TakeWhile(o => !ReferenceEquals(o.Operation, onlineWork))];
        MigrationOperation? locks = OnExistingTables(before.Select(o => o.Operation)).FirstOrDefault(KeepsTableLock);
        return locks is null ? null : before.First(o => ReferenceEquals(o.Operation, locks));
    }

    public static bool IsSchemaChange(MigrationOperation op) =>
        op is AddColumnOperation or DropColumnOperation or AlterColumnOperation
           or RenameColumnOperation or RenameTableOperation or CreateTableOperation
           or DropTableOperation or CreateIndexOperation or DropIndexOperation
           or AddForeignKeyOperation or DropForeignKeyOperation or AddPrimaryKeyOperation
           or DropPrimaryKeyOperation or AddUniqueConstraintOperation or DropUniqueConstraintOperation
           or AddCheckConstraintOperation or DropCheckConstraintOperation;

    public static bool IsUpdateOrDelete(MigrationOperation op, ProviderProfile provider) =>
        op is UpdateDataOperation or DeleteDataOperation
        || (op is SqlOperation sql
            && ExecutedSql(sql, provider) is var text
            && (StartsStatement(text, "UPDATE") || StartsStatement(text, "DELETE")));

    public static bool IsBackfill(MigrationOperation op, ProviderProfile provider) =>
        op is UpdateDataOperation
        || (op is SqlOperation sql && StartsStatement(ExecutedSql(sql, provider), "UPDATE"));

    /// <summary>True for an operation that destroys data (drop column/table, delete/truncate rows) —
    /// including the raw-SQL forms, so a destructive Down written as <c>migrationBuilder.Sql("DELETE ...")</c>
    /// is caught the same as the typed operation (MC0009).</summary>
    public static bool IsDestructive(MigrationOperation op, ProviderProfile provider) =>
        op is DropColumnOperation or DropTableOperation or DeleteDataOperation
        || (op is SqlOperation sql
            && ExecutedSql(sql, provider) is var text
            && (StartsStatement(text, "DELETE")
                || StartsStatement(text, "TRUNCATE")
                || StatementsStartingWith(text, "DROP").Any(statement => !DropWithoutData().IsMatch(statement))));

    /// <summary>What the operation runs. The body of a routine only runs when somebody calls it.</summary>
    public static string ExecutedSql(SqlOperation operation, ProviderProfile provider)
    {
        string sql = operation.Sql ?? "";
        return provider.RoutineBodyEndsWithBatch
            ? string.Join(";\n", BatchSeparator().Split(sql)
                .Where(batch => !RoutineDefinition().IsMatch(SkipLeadingComments(batch, hashComments: false))))
            : sql;
    }

    /// <summary>The line on which the SQL Server provider of EF Core starts another batch.</summary>
    [GeneratedRegex(@"^[ \t]*GO(?:[ \t].*)?\r?$", RegexOptions.IgnoreCase | RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex BatchSeparator();

    [GeneratedRegex(
        @"\A(CREATE(\s+OR\s+ALTER)?|ALTER)\s+(PROC|PROCEDURE|FUNCTION|TRIGGER)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex RoutineDefinition();

    /// <summary>A closed list. With CASCADE anything can go, for example the columns of a dropped type. T-SQL needs no
    /// <c>;</c>, so a statement that does destroy data can follow in the same text.</summary>
    [GeneratedRegex(
        @"\ADROP\s+((MATERIALIZED\s+)?VIEW|INDEX|TRIGGER|FUNCTION|PROC|PROCEDURE|TYPE|SEQUENCE|RULE|POLICY|SYNONYM|STATISTICS)\b(?!.*\b(CASCADE|TABLE|DELETE|TRUNCATE)\b)",
        RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.CultureInvariant)]
    private static partial Regex DropWithoutData();

    /// <summary>True for raw SQL no rule can analyze: a <see cref="SqlOperation"/> that is not made only of
    /// the statements the tool itself recommends. Shared by MC0010 and the coverage counts.</summary>
    public static bool IsUnanalyzedSql(MigrationOperation op, MigrationInfo migration, AnalysisContext ctx)
    {
        if (op is not SqlOperation sql)
            return false;

        string[] statements = StatementsOf(sql);
        return !IsAdviceWithoutTableLock(sql, statements) && !IsOnlineAdvice(sql, statements, migration, ctx);
    }

    /// <summary>True when the provider's value generation strategy makes the column an identity or serial one.</summary>
    public static bool HasIdentityStrategy(MigrationOperation operation, string annotationName) =>
        operation.FindAnnotation(annotationName)?.Value?.ToString() is { } strategy
        && (strategy.Contains("Identity", StringComparison.OrdinalIgnoreCase)
            || strategy.Contains("Serial", StringComparison.OrdinalIgnoreCase));

    /// <summary>True when the operation carries the boolean annotation set to <c>true</c> — the condition
    /// the providers' SQL generators test.</summary>
    public static bool HasTrueAnnotation(MigrationOperation op, string? annotationName) =>
        annotationName is not null && op.FindAnnotation(annotationName)?.Value is true;

    /// <summary>True when the provider the migrations were compiled against turns the operation into a non-blocking
    /// drop. Older versions ignore the annotation.</summary>
    public static bool DropsIndexWithoutBlocking(DropIndexOperation op, MigrationInfo migration, ProviderProfile provider) =>
        migration.ProviderPackageVersion?.Major >= provider.NonBlockingDropIndexProviderMajorVersion
        && HasTrueAnnotation(op, provider.NonBlockingIndexAnnotation);

    /// <summary>
    /// True when any statement in <paramref name="sql"/> begins with <paramref name="keyword"/>, after
    /// skipping leading <c>--</c> line comments and <c>/* ... */</c> block comments. Statements are
    /// split on <c>;</c> outside single-quoted literals and comments, so a semicolon inside
    /// <c>'a; UPDATE b'</c> does not fabricate a statement. Still a scan rather than a parser (SPEC §8),
    /// but anchoring at a statement start avoids matching the keyword inside DDL — "ON DELETE CASCADE",
    /// "AFTER UPDATE".
    /// </summary>
    public static bool StartsStatement(string sql, string keyword) => StatementsStartingWith(sql, keyword).Any();

    private static IEnumerable<string> StatementsStartingWith(string sql, string keyword) =>
        SplitStatements(sql)
            .Select(statement => SkipLeadingComments(statement))
            .Where(statement => statement.StartsWith(keyword, StringComparison.OrdinalIgnoreCase)
                && (statement.Length == keyword.Length || char.IsWhiteSpace(statement[keyword.Length])));

    /// <summary>
    /// True when every statement of the operation is one the safe alternatives of MC0003, MC0008 or MC0018
    /// tell the user to write. A closed list matched at the statement start; blank statements (the rest
    /// after a final <c>;</c>) are ignored, but an operation with nothing else is not advice.
    /// <c>#</c> is read as text, not as MySQL's comment: on PostgreSQL it is an operator
    /// (<c>data #>> '{a}'</c>), and a comment there would hide the statements after it.
    /// </summary>
    private static bool IsAdviceWithoutTableLock(SqlOperation operation, string[] statements) =>
        statements.Length > 0
            && statements.All(statement =>
                SetsOnlyLockTimeout(statement)
                // Without suppressTransaction this is not the advice: PostgreSQL rejects CONCURRENTLY
                // inside a transaction.
                || (operation.SuppressTransaction && ConcurrentIndexStart().IsMatch(statement)));

    /// <summary>
    /// The same for the raw SQL MC0003, MC0004, MC0005 and MC0015 advise where the server works online. The advice says
    /// "with suppressTransaction: true, or alone in its migration", so it is not followed when an earlier lock of
    /// the transaction keeps others out during the work. Only one statement was measured in an operation.
    /// </summary>
    private static bool IsOnlineAdvice(
        SqlOperation operation, string[] statements, MigrationInfo migration, AnalysisContext ctx)
    {
        string[] online = [.. statements.Where(statement => !SetsOnlyLockTimeout(statement))];
        return online is [var statement]
            && ctx.Provider.IsAdvisedOnlineStatement(statement)
            && LockBefore(operation, migration, ctx) is null;
    }

    /// <summary>Empty when nothing can be said about the text.</summary>
    private static string[] StatementsOf(SqlOperation operation) =>
        // MySQL and MariaDB execute the content of these "comments".
        Mentions(operation.Sql, "/*!") || Mentions(operation.Sql, "/*M!")
            ? []
            : [.. SplitStatements(operation.Sql ?? string.Empty, hashComments: false)
                .Select(statement => SkipLeadingComments(statement, hashComments: false))
                .Where(statement => statement.Length > 0)];

    /// <summary>Nothing may follow the value: T-SQL needs no <c>;</c> between statements and MySQL's SET
    /// takes a list, so a match on the start alone could hide an UPDATE.</summary>
    private static bool SetsOnlyLockTimeout(string statement) => IsWhole(SetLockTimeout().Match(statement), statement);

    /// <summary>True when only comments follow the match, which starts where the statement does.</summary>
    public static bool IsWhole(Match match, string statement) =>
        match.Success && SkipLeadingComments(statement[match.Length..], hashComments: false).Length == 0;

    [GeneratedRegex(
        @"\ASET\s+((SESSION|LOCAL)\s+)?(lock_timeout|lock_wait_timeout)\b\s*(=|TO\b)?\s*('[^']*'|-?\w+)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SetLockTimeout();

    [GeneratedRegex(
        @"\A(CREATE\s+(UNIQUE\s+)?|DROP\s+)INDEX\s+CONCURRENTLY\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ConcurrentIndexStart();

    /// <summary>
    /// Splits on <c>;</c> that are outside single-quoted literals (with <c>''</c> escapes), PostgreSQL
    /// dollar-quoted strings (<c>$$...$$</c> / <c>$tag$...$tag$</c>), and <c>--</c> / <c>#</c> line
    /// comments and <c>/* */</c> block comments. An unterminated literal, dollar-quote or block comment
    /// swallows the rest — conservative: no statement gets fabricated from unparseable text.
    /// </summary>
    private static IEnumerable<string> SplitStatements(string sql, bool hashComments = true)
    {
        int start = 0;
        int i = 0;
        while (i < sql.Length)
        {
            char c = sql[i];
            if (c == '\'')
            {
                i++;
                while (i < sql.Length)
                {
                    if (sql[i] == '\'')
                    {
                        if (i + 1 < sql.Length && sql[i + 1] == '\'')
                        {
                            i += 2; // '' is an escaped quote, the literal continues
                            continue;
                        }

                        i++;
                        break;
                    }

                    i++;
                }
            }
            else if (c == '$' && TryReadDollarQuoteDelimiter(sql, i, out string delimiter))
            {
                int close = sql.IndexOf(delimiter, i + delimiter.Length, StringComparison.Ordinal);
                i = close < 0 ? sql.Length : close + delimiter.Length;
            }
            else if (IsLineCommentStart(sql, i, hashComments))
            {
                int newline = sql.IndexOf('\n', i);
                i = newline < 0 ? sql.Length : newline + 1;
            }
            else if (c == '/' && i + 1 < sql.Length && sql[i + 1] == '*')
            {
                int close = sql.IndexOf("*/", i + 2, StringComparison.Ordinal);
                i = close < 0 ? sql.Length : close + 2;
            }
            else if (c == ';')
            {
                yield return sql[start..i];
                i++;
                start = i;
            }
            else
            {
                i++;
            }
        }

        if (start < sql.Length)
            yield return sql[start..];
    }

    /// <summary>Skips whitespace, <c>--</c> / <c>#</c> line comments and <c>/* */</c> block comments at
    /// the start of a statement. An unterminated block comment swallows the rest — nothing to match then
    /// anyway.</summary>
    private static string SkipLeadingComments(string statement, bool hashComments = true)
    {
        int i = 0;
        while (i < statement.Length)
        {
            if (char.IsWhiteSpace(statement[i]))
            {
                i++;
            }
            else if (IsLineCommentStart(statement, i, hashComments))
            {
                int newline = statement.IndexOf('\n', i);
                if (newline < 0)
                    return string.Empty;
                i = newline + 1;
            }
            else if (i + 1 < statement.Length && statement[i] == '/' && statement[i + 1] == '*')
            {
                int close = statement.IndexOf("*/", i + 2, StringComparison.Ordinal);
                if (close < 0)
                    return string.Empty;
                i = close + 2;
            }
            else
            {
                break;
            }
        }

        return statement[i..];
    }

    /// <summary>A line comment starts at <c>--</c> (all providers) or <c>#</c> (MySQL).</summary>
    private static bool IsLineCommentStart(string sql, int i, bool hashComments) =>
        (hashComments && sql[i] == '#')
        || (sql[i] == '-' && i + 1 < sql.Length && sql[i + 1] == '-');

    /// <summary>
    /// Reads a PostgreSQL dollar-quote opening delimiter at <paramref name="i"/> (<c>$$</c> or
    /// <c>$tag$</c>) — a <c>$</c>, optional identifier tag, and a closing <c>$</c>. Returns false when the
    /// <c>$</c> is not a dollar-quote (e.g. a stray <c>$</c> in text), so it is treated as an ordinary char.
    /// </summary>
    private static bool TryReadDollarQuoteDelimiter(string sql, int i, out string delimiter)
    {
        int j = i + 1;
        while (j < sql.Length && (char.IsLetterOrDigit(sql[j]) || sql[j] == '_'))
            j++;

        if (j < sql.Length && sql[j] == '$')
        {
            delimiter = sql[i..(j + 1)];
            return true;
        }

        delimiter = string.Empty;
        return false;
    }

    // PostgreSQL/SQL Server use "lock_timeout"; MySQL uses "lock_wait_timeout" (and
    // "innodb_lock_wait_timeout"), which does not contain the substring "lock_timeout".
    public static bool MentionsLockTimeout(string? sql) =>
        Mentions(sql, "lock_timeout") || Mentions(sql, "lock_wait_timeout");

    /// <summary>True when the text has a CREATE INDEX. Columnstore, full-text and other special ones are left out.</summary>
    public static bool LooksLikeCreateIndex(string sql) => CreateIndex().IsMatch(sql);

    [GeneratedRegex(@"\bCREATE\s+(UNIQUE\s+)?((NON)?CLUSTERED\s+)?INDEX\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex CreateIndex();

    /// <summary>True when the text contains the name as a whole word.</summary>
    public static bool MentionsName(string sql, string name) =>
        Regex.IsMatch(sql, $@"(?<!\w){Regex.Escape(name)}(?!\w)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public static bool Mentions(string? text, string keyword) =>
        text is not null && text.Contains(keyword, StringComparison.OrdinalIgnoreCase);
}
