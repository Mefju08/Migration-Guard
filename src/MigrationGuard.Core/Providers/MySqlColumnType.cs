using System.Globalization;

namespace MigrationGuard.Core;

/// <summary>
/// Minimal parse of a MySQL column type into a lowercase base name plus its numeric modifiers — just
/// enough for MC0005 to recognize the one documented no-rewrite change on MySQL: widening a VARCHAR
/// within the same length-byte class (MySQL 8.4 InnoDB online DDL). Any charset/collation suffix or
/// other trailing text after the modifier segment makes the parse fail, so the column is treated
/// conservatively as a rewrite. Not a general SQL type parser.
/// </summary>
internal sealed class MySqlColumnType
{
    private MySqlColumnType(string baseName, IReadOnlyList<int> modifiers)
    {
        BaseName = baseName;
        Modifiers = modifiers;
    }

    /// <summary>Normalized lowercase base name with the modifier segment removed, e.g. "varchar" for "varchar(50)".</summary>
    public string BaseName { get; }

    /// <summary>Numeric type modifiers, e.g. [50] for varchar(50). Empty when the type has none.</summary>
    public IReadOnlyList<int> Modifiers { get; }

    /// <summary>Maps the other names of a type to the one EF Core writes.</summary>
    private static string Normalize(string baseName) => baseName switch
    {
        "integer" => "int",
        "numeric" => "decimal",
        _ => baseName,
    };

    public static MySqlColumnType? TryParse(string? columnType)
    {
        if (string.IsNullOrWhiteSpace(columnType))
            return null;

        string text = columnType.Trim().ToLowerInvariant();
        var modifiers = new List<int>();

        int open = text.IndexOf('(');
        if (open >= 0)
        {
            int close = text.IndexOf(')', open);
            if (close < 0)
                return null;

            // Trailing text after the modifier segment (e.g. a "CHARACTER SET utf8mb4" clause) is not
            // modeled — bail so the caller treats the change conservatively.
            if (close != text.Length - 1)
                return null;

            foreach (string part in text[(open + 1)..close].Split(','))
            {
                if (!int.TryParse(part.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int modifier))
                    return null;
                modifiers.Add(modifier);
            }

            text = text[..open].Trim();
        }

        if (text.Length == 0 || text.Contains(' '))
            return null;

        return new MySqlColumnType(Normalize(text), modifiers);
    }
}
