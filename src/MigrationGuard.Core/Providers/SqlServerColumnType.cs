using System.Globalization;

namespace MigrationGuard.Core;

/// <summary>
/// Minimal parse of a SQL Server column type for MC0005: a lowercase base name, the length or precision and the scale.
/// Two names of one type become equal, e.g. <c>decimal</c> and <c>decimal(18,0)</c>. Not a general SQL type parser.
/// </summary>
/// <param name="BaseName">E.g. "nvarchar" for "nvarchar(50)".</param>
/// <param name="Size">Length or precision, <see cref="Max"/> for <c>(max)</c>, or null when the type has none.</param>
/// <param name="Scale">Scale of a <c>decimal</c> or <c>numeric</c>.</param>
internal sealed record SqlServerColumnType(string BaseName, int? Size, int? Scale)
{
    public const int Max = int.MaxValue;

    /// <summary>A <c>float</c> with a precision up to this one is a <c>real</c>.</summary>
    private const int RealPrecision = 24;

    public static SqlServerColumnType? TryParse(string? columnType)
    {
        if (string.IsNullOrWhiteSpace(columnType))
            return null;

        string text = columnType.Trim().ToLowerInvariant();
        var modifiers = new List<int>();
        int open = text.IndexOf('(');
        if (open >= 0)
        {
            // Text after the modifiers, such as a collation, is not modeled.
            if (text.IndexOf(')', open) != text.Length - 1)
                return null;

            foreach (string part in text[(open + 1)..^1].Split(',', StringSplitOptions.TrimEntries))
            {
                if (part == "max")
                    modifiers.Add(Max);
                else if (int.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out int modifier))
                    modifiers.Add(modifier);
                else
                    return null;
            }

            text = text[..open].TrimEnd();
        }

        return (text, modifiers) switch
        {
            (_, { Count: > 2 }) => null,
            ("integer", []) => new("int", null, null),
            ("decimal" or "numeric", []) => new(text, 18, 0),
            ("decimal" or "numeric", [int precision]) => new(text, precision, 0),
            ("datetime2" or "datetimeoffset" or "time", []) => new(text, 7, null),
            ("float", [<= RealPrecision]) => new("real", null, null),
            ("float", _) => new("float", null, null),
            (_, []) => new(text, null, null),
            (_, [int size]) => new(text, size, null),
            _ => new(text, modifiers[0], modifiers[1]),
        };
    }
}
