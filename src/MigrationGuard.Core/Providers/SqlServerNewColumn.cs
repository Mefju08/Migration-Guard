using System.Text.RegularExpressions;

namespace MigrationGuard.Core;

/// <summary>
/// Which NOT NULL columns with a default SQL Server adds without touching the rows: the default has to be a runtime
/// constant, the type one of limited size. Both lists are closed and measured by the lock lab, in an edition with the
/// features of Enterprise; everything else may rewrite the table.
/// https://learn.microsoft.com/sql/t-sql/statements/alter-table-transact-sql#adding-not-null-columns-as-an-online-operation
/// </summary>
internal static partial class SqlServerNewColumn
{
    /// <param name="columnType">The store type, when the migration names it.</param>
    /// <param name="defaultValueSql">The whole default expression, or null when the default is a constant value.</param>
    public static bool ChangesOnlyMetadata(string? columnType, string? defaultValueSql) =>
        HasLimitedSize(SqlServerColumnType.TryParse(columnType))
        && (defaultValueSql is null || RuntimeConstant().IsMatch(DefaultExpression.WithoutOuterParentheses(defaultValueSql)));

    private static bool HasLimitedSize(SqlServerColumnType? type) => type switch
    {
        null or { Size: SqlServerColumnType.Max } => false,
        {
            BaseName: "bit" or "tinyint" or "smallint" or "int" or "bigint" or "decimal" or "numeric" or "money" or "smallmoney"
                or "float" or "real" or "date" or "time" or "smalldatetime" or "datetime" or "datetime2" or "datetimeoffset"
                or "uniqueidentifier"
        } => true,
        { BaseName: "char" or "varchar" or "nchar" or "nvarchar" or "binary" or "varbinary", Size: not null } => true,
        _ => false,
    };

    [GeneratedRegex(
        """
        \A(
            (getdate|getutcdate|sysdatetime|sysutcdatetime|sysdatetimeoffset)\s*\(\s*\)
          | current_timestamp
          | [+-]?[0-9]+(\.[0-9]+)?
          | 0x[0-9a-f]*
          | N?'([^']|'')*'
        )\z
        """,
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.IgnorePatternWhitespace)]
    private static partial Regex RuntimeConstant();
}
