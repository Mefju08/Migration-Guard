using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace MigrationGuard.Core.Release;

/// <summary>Tells whether raw SQL of a released migration may have left something that uses an object, such as a view.</summary>
internal static partial class RawSqlSearch
{
    /// <summary>
    /// Every statement starts with a word that only changes rows. The text is split at every semicolon, also one in
    /// quotes or in a comment: the rest then starts with something else and counts as a mention.
    /// </summary>
    [GeneratedRegex(@"\A(\s*(INSERT|UPDATE|DELETE)\b[^;]*(;|\z))+\s*\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex DataChangeRegex();

    /// <summary>
    /// Words that may start a statement of another kind inside, because T-SQL needs no semicolon between statements,
    /// and comments that MySQL (<c>/*!</c>) and MariaDB (<c>/*M!</c>) execute.
    /// </summary>
    [GeneratedRegex(@"\b(CREATE|ALTER|EXEC|EXECUTE|CALL|MERGE|DO)\b|/\*M?!", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex OtherEffectRegex();

    public static bool MayLeaveUseOf(SqlOperation operation, IReadOnlyCollection<string> names) =>
        names.Any(name => WholeWords.Contains(operation.Sql, name)) && !OnlyChangesRows(operation.Sql);

    private static bool OnlyChangesRows(string sql) => DataChangeRegex().IsMatch(sql) && !OtherEffectRegex().IsMatch(sql);
}
