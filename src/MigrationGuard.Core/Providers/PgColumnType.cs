using System.Globalization;

namespace MigrationGuard.Core;

/// <summary>
/// Minimal parse of a PostgreSQL column type into a normalized base name plus its numeric type
/// modifiers — just enough for MC0005 to recognize the documented no-rewrite changes (PostgreSQL 9.2
/// release notes: widening varchar/varbit/numeric and the analogous interval/timestamp cases).
/// Handles modifiers mid-string ("timestamp(3) with time zone"). Not a general SQL type parser.
/// </summary>
internal sealed class PgColumnType
{
    private const int MaxTimestampPrecision = 6;

    private PgColumnType(string baseName, IReadOnlyList<int> modifiers)
    {
        BaseName = baseName;
        Modifiers = modifiers;
    }

    /// <summary>Lowercase base name with the modifier segment removed and aliases normalized
    /// (varchar → character varying, decimal → numeric, timestamptz → timestamp with time zone, …).</summary>
    public string BaseName { get; }

    /// <summary>Numeric type modifiers, e.g. [50] for varchar(50), [10, 2] for numeric(10,2). Empty = unconstrained.</summary>
    public IReadOnlyList<int> Modifiers { get; }

    public bool IsUnconstrained => Modifiers.Count == 0;

    public static PgColumnType? TryParse(string? columnType)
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

            foreach (string part in text[(open + 1)..close].Split(','))
            {
                if (!int.TryParse(part.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int modifier))
                    return null;
                modifiers.Add(modifier);
            }

            text = (text[..open] + text[(close + 1)..]).Trim();
        }

        string baseName = Normalize(string.Join(' ', text.Split(' ', StringSplitOptions.RemoveEmptyEntries)));

        // timestamp(6) holds as many digits as a plain timestamp, and PostgreSQL treats them alike (measured).
        if (baseName.StartsWith("timestamp ", StringComparison.Ordinal) && modifiers is [MaxTimestampPrecision])
            modifiers.Clear();

        return new PgColumnType(baseName, modifiers);
    }

    private static string Normalize(string baseName) => baseName switch
    {
        "varchar" => "character varying",
        "char" or "character" => "character",
        "varbit" => "bit varying",
        "decimal" => "numeric",
        "int" or "int4" => "integer",
        "int2" => "smallint",
        "int8" => "bigint",
        "bool" => "boolean",
        "float4" => "real",
        "float8" => "double precision",
        "timestamptz" => "timestamp with time zone",
        "timestamp" => "timestamp without time zone",
        _ => baseName,
    };
}
