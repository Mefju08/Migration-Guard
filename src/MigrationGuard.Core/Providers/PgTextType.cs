using System.Globalization;

namespace MigrationGuard.Core;

/// <summary>
/// Minimal parse of a PostgreSQL character column type (<c>text</c> / <c>character varying(n)</c> /
/// <c>varchar</c>) — just enough for MC0005 to recognize the verified no-rewrite widening cases.
/// Not a general SQL type parser.
/// </summary>
internal sealed class PgTextType
{
    private PgTextType(bool isText, bool isVarchar, int? length)
    {
        IsText = isText;
        IsVarchar = isVarchar;
        Length = length;
    }

    public bool IsText { get; }
    public bool IsVarchar { get; }
    public int? Length { get; }

    public static PgTextType? TryParse(string columnType)
    {
        string normalized = columnType.Trim().ToLowerInvariant();

        if (normalized == "text")
            return new PgTextType(isText: true, isVarchar: false, length: null);

        if (normalized.StartsWith("character varying", StringComparison.Ordinal) ||
            normalized.StartsWith("varchar", StringComparison.Ordinal))
            return new PgTextType(isText: false, isVarchar: true, length: ExtractLength(normalized));

        return null;
    }

    private static int? ExtractLength(string normalized)
    {
        int open = normalized.IndexOf('(');
        int close = normalized.IndexOf(')');
        if (open < 0 || close < open)
            return null;

        string inner = normalized.Substring(open + 1, close - open - 1).Trim();
        return int.TryParse(inner, NumberStyles.Integer, CultureInfo.InvariantCulture, out int length) ? length : null;
    }
}
