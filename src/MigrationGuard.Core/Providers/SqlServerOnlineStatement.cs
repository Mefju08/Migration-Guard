using System.Text.RegularExpressions;

namespace MigrationGuard.Core;

/// <summary>
/// The statements with ONLINE = ON the safe alternatives for SQL Server tell the user to write, in the shapes the lock
/// lab measured. T-SQL needs no <c>;</c> between statements, so a pattern describes the whole statement: text it does
/// not know could be another statement. This is no SQL parser (SPEC §8), and whatever does not match gets reported.
/// </summary>
internal static partial class SqlServerOnlineStatement
{
    private const string Name = """(\[[^\]]+\]|"[^"]+"|[\w@#$]+)""";
    private const string Table = $@"{Name}(\s*\.\s*{Name}){{0,3}}";
    private const string Columns = @"\([^()]+\)";
    private const string Online = @"\s*WITH\s*\(\s*ONLINE\s*=\s*ON\s*\)";

    /// <summary>MC0003 and MC0015.</summary>
    public static bool BuildsIndex(string statement) =>
        Ops.IsWhole(Index().Match(statement), statement) || Ops.IsWhole(UniqueConstraint().Match(statement), statement);

    /// <summary>MC0004 and MC0005. Without NULL or NOT NULL the column becomes nullable, which nobody advises.</summary>
    public static bool AltersColumn(string statement) => Ops.IsWhole(Column().Match(statement), statement);

    /// <summary>True when the text asks for an online build anywhere.</summary>
    public static bool HasOnlineOption(string sql) => Option().IsMatch(sql);

    [GeneratedRegex(@"\bONLINE\s*=\s*ON\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Option();

    [GeneratedRegex(
        $@"\ACREATE\s+(UNIQUE\s+)?(NONCLUSTERED\s+)?INDEX\s+{Name}\s+ON\s+{Table}\s*{Columns}(\s*INCLUDE\s*{Columns})?(\s*WHERE\s+{Name}\s+IS\s+NOT\s+NULL)?{Online}",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Index();

    [GeneratedRegex(
        $@"\AALTER\s+TABLE\s+{Table}\s+ADD\s+CONSTRAINT\s+{Name}\s+UNIQUE\s*{Columns}{Online}",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex UniqueConstraint();

    [GeneratedRegex(
        $@"\AALTER\s+TABLE\s+{Table}\s+ALTER\s+COLUMN\s+{Name}\s+{Name}(\s*{Columns})?\s+(NOT\s+)?NULL{Online}",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Column();
}
