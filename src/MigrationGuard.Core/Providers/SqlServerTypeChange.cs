namespace MigrationGuard.Core;

/// <summary>
/// What a change of a column's type costs on SQL Server (MC0005). Microsoft does not document it, so there are only the
/// classes of changes the lock lab measured (docs/evidence/lock-matrix.md); the cost of any other one is unknown.
/// </summary>
/// <param name="From">Base name of the old type.</param>
/// <param name="To">Base name of the new type.</param>
/// <param name="Size">What happens to the length or the precision.</param>
/// <param name="Scale">What happens to the scale.</param>
internal sealed record SqlServerTypeChange(
    string From, string To, SqlServerTypeChange.Direction Size, SqlServerTypeChange.Direction Scale)
{
    internal enum Direction
    {
        /// <summary>One of the types has no such number.</summary>
        NotComparable,
        Same,
        Grows,
        Shrinks,
        ToMax,
        FromMax,
        StaysMax,
    }

    /// <summary>One change of every class that reads or rewrites all rows. The numbers stand for any others that change in
    /// the same direction.</summary>
    internal static readonly (string From, string To)[] MeasuredAsHeavy =
    [
        // Character and binary types.
        ("nvarchar(50)", "nvarchar(40)"), ("nvarchar(50)", "nvarchar(max)"), ("nvarchar(max)", "nvarchar(100)"),
        ("varchar(50)", "varchar(40)"), ("varchar(50)", "varchar(max)"), ("varchar(max)", "varchar(100)"),
        ("varbinary(50)", "varbinary(40)"), ("varbinary(50)", "varbinary(max)"), ("varbinary(max)", "varbinary(100)"),
        ("nchar(10)", "nchar(20)"), ("nchar(20)", "nchar(10)"), ("char(10)", "char(20)"), ("char(20)", "char(10)"),
        ("binary(10)", "binary(20)"), ("binary(20)", "binary(10)"),
        ("nvarchar(50)", "varchar(50)"), ("nvarchar(50)", "varchar(100)"), ("nvarchar(50)", "varchar(40)"), ("nvarchar(50)", "varchar(max)"),
        ("varchar(50)", "nvarchar(50)"), ("varchar(50)", "nvarchar(100)"), ("varchar(50)", "nvarchar(40)"), ("varchar(50)", "nvarchar(max)"),
        ("nvarchar(max)", "varchar(max)"), ("varchar(max)", "nvarchar(max)"), ("nvarchar(max)", "varchar(100)"), ("varchar(max)", "nvarchar(100)"),
        ("char(10)", "varchar(10)"), ("varchar(10)", "char(10)"), ("nchar(10)", "nvarchar(10)"), ("nvarchar(10)", "nchar(10)"),

        // Whole numbers.
        ("bit", "tinyint"), ("bit", "int"), ("tinyint", "bit"), ("int", "bit"),
        ("tinyint", "smallint"), ("tinyint", "int"), ("tinyint", "bigint"), ("smallint", "int"), ("smallint", "bigint"), ("int", "bigint"),
        ("bigint", "int"), ("bigint", "smallint"), ("bigint", "tinyint"), ("int", "smallint"), ("int", "tinyint"), ("smallint", "tinyint"),

        // Other numbers.
        ("decimal(10,2)", "numeric(10,2)"), ("numeric(10,2)", "decimal(10,2)"), ("numeric(10,2)", "numeric(12,2)"),
        ("decimal(10,2)", "decimal(12,2)"), ("decimal(10,2)", "decimal(12,4)"), ("decimal(10,2)", "decimal(10,4)"), ("decimal(10,2)", "decimal(8,2)"),
        ("decimal(10,2)", "decimal(10,0)"), ("decimal(10,2)", "decimal(12,0)"), ("decimal(10,2)", "decimal(8,4)"),
        ("int", "decimal(18,2)"), ("decimal(18,2)", "int"), ("bigint", "decimal(20,0)"), ("decimal(20,0)", "bigint"),
        ("int", "float"), ("float", "int"), ("int", "real"), ("real", "float"), ("float", "real"), ("float", "decimal(18,2)"), ("decimal(18,2)", "float"),
        ("money", "decimal(19,4)"), ("decimal(19,4)", "money"), ("smallmoney", "money"), ("money", "smallmoney"),

        // Date and time.
        ("datetime", "datetime2"), ("datetime2", "datetime"), ("datetime2", "datetimeoffset"), ("datetimeoffset", "datetime2"),
        ("datetime", "datetimeoffset"), ("datetimeoffset", "datetime"), ("smalldatetime", "datetime2"), ("smalldatetime", "datetime"),
        ("datetime", "date"), ("date", "datetime"), ("datetime2", "date"), ("date", "datetime2"), ("date", "datetimeoffset"),
        ("datetime2(7)", "datetime2(6)"), ("datetime2(6)", "datetime2(7)"),
        ("datetimeoffset(7)", "datetimeoffset(0)"), ("datetimeoffset(0)", "datetimeoffset(7)"), ("time(7)", "time(0)"), ("time(0)", "time(7)"),

        // To and from text.
        ("int", "nvarchar(50)"), ("nvarchar(50)", "int"), ("int", "varchar(50)"), ("varchar(50)", "int"),
        ("uniqueidentifier", "nvarchar(50)"), ("nvarchar(50)", "uniqueidentifier"), ("uniqueidentifier", "varchar(50)"), ("varchar(50)", "uniqueidentifier"),
        ("int", "nvarchar(max)"), ("bigint", "nvarchar(50)"), ("nvarchar(50)", "bigint"), ("bit", "nvarchar(50)"), ("nvarchar(50)", "bit"),
        ("decimal(18,2)", "nvarchar(50)"), ("nvarchar(50)", "decimal(18,2)"), ("nvarchar(50)", "float"),
        ("datetime2", "nvarchar(50)"), ("nvarchar(50)", "datetime2"), ("nvarchar(50)", "datetimeoffset"),
    ];

    /// <summary>The same for changes of metadata only.</summary>
    internal static readonly (string From, string To)[] MeasuredAsLight =
    [
        ("nvarchar(50)", "nvarchar(100)"), ("varchar(50)", "varchar(100)"), ("varbinary(50)", "varbinary(100)"),
        ("ntext", "nvarchar(max)"), ("text", "varchar(max)"), ("image", "varbinary(max)"),
    ];

    private static readonly Dictionary<SqlServerTypeChange, RewriteRisk> Measured = MeasuredAsHeavy
        .Select(change => (Class: Of(change.From, change.To)!, Risk: RewriteRisk.Certain))
        .Concat(MeasuredAsLight.Select(change => (Class: Of(change.From, change.To)!, Risk: RewriteRisk.None)))
        .ToDictionary(change => change.Class, change => change.Risk);

    /// <summary>The class of a change, or null when one of the types is not understood.</summary>
    public static SqlServerTypeChange? Of(string? oldType, string? newType) =>
        SqlServerColumnType.TryParse(oldType) is { } from && SqlServerColumnType.TryParse(newType) is { } to ? Of(from, to) : null;

    public static RewriteRisk Rewrites(string? oldType, string? newType)
    {
        if (SqlServerColumnType.TryParse(oldType) is not { } from || SqlServerColumnType.TryParse(newType) is not { } to)
            return RewriteRisk.Possible;

        return from == to ? RewriteRisk.None : Measured.GetValueOrDefault(Of(from, to), RewriteRisk.Possible);
    }

    private static SqlServerTypeChange Of(SqlServerColumnType from, SqlServerColumnType to) =>
        new(from.BaseName, to.BaseName, Compare(from.Size, to.Size), Compare(from.Scale, to.Scale));

    private static Direction Compare(int? from, int? to) => (from, to) switch
    {
        (SqlServerColumnType.Max, SqlServerColumnType.Max) => Direction.StaysMax,
        (SqlServerColumnType.Max, _) => Direction.FromMax,
        (_, SqlServerColumnType.Max) => Direction.ToMax,
        (null, _) or (_, null) => Direction.NotComparable,
        _ when from == to => Direction.Same,
        _ => from < to ? Direction.Grows : Direction.Shrinks,
    };
}
