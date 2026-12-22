using Microsoft.EntityFrameworkCore.Migrations.Operations;
using MigrationGuard.Core.Tests.Support;

namespace MigrationGuard.Core.Tests;

public class AlterColumnTypeRuleTests
{
    private readonly AlterColumnTypeRule _rule = new();

    [Fact]
    public void Analyze_IntToBigint_OnPostgreSql_ReportsError()
    {
        MigrationInfo migration = Build.Migration(
            "001_Widen",
            [Build.AlterColumnType("Orders", "Id", typeof(int), typeof(long), "integer", "bigint")]);

        Diagnostic diagnostic = Assert.Single(_rule.Analyze(migration, Build.PostgreSql()));

        Assert.Equal(RuleIds.MC0005, diagnostic.RuleId);
        Assert.Equal(Severity.Error, diagnostic.Severity);
        Assert.Contains("Id", diagnostic.Message);
    }

    [Fact]
    public void Analyze_VarcharWidened_OnPostgreSql_IsSilent()
    {
        // Verified no-rewrite case: widening a varchar length limit.
        MigrationInfo migration = Build.Migration(
            "002_Widen",
            [Build.AlterColumnType("Users", "Name", typeof(string), typeof(string), "character varying(50)", "character varying(200)")]);

        Assert.Empty(_rule.Analyze(migration, Build.PostgreSql()));
    }

    [Fact]
    public void Analyze_VarcharToText_OnPostgreSql_IsSilent()
    {
        MigrationInfo migration = Build.Migration(
            "003_ToText",
            [Build.AlterColumnType("Users", "Bio", typeof(string), typeof(string), "character varying(200)", "text")]);

        Assert.Empty(_rule.Analyze(migration, Build.PostgreSql()));
    }

    [Theory]
    // Documented no-rewrite widenings (PostgreSQL 9.2 release notes): varchar/varbit length, numeric
    // precision (same scale) or unconstraining, and the analogous interval/timestamp cases.
    [InlineData("character varying(50)", "varchar(100)")]
    [InlineData("varchar(50)", "character varying")]
    [InlineData("bit varying(8)", "bit varying(16)")]
    [InlineData("numeric(10,2)", "numeric(14,2)")]
    [InlineData("numeric(10,2)", "numeric")]
    [InlineData("timestamp(3) with time zone", "timestamp(6) with time zone")]
    [InlineData("timestamptz(3)", "timestamp with time zone")]
    [InlineData("timestamptz", "timestamp(6) with time zone")] // 6 digits is all the type holds; measured
    [InlineData("timestamp", "timestamp(6)")]
    [InlineData("interval(2)", "interval")]
    [InlineData("text", "character varying")]
    public void Analyze_DocumentedNoRewriteWidening_IsSilent(string oldType, string newType)
    {
        MigrationInfo migration = Build.Migration(
            "006_Widen",
            [Build.AlterColumnType("Users", "Col", typeof(string), typeof(string), oldType, newType)]);

        Assert.Empty(_rule.Analyze(migration, Build.PostgreSql()));
    }

    [Theory]
    // Narrowing, scale changes and cross-type changes are NOT covered by the citation -> rewrite.
    [InlineData("character varying(100)", "character varying(50)")]   // narrowing
    [InlineData("character varying", "character varying(50)")]        // adding a limit
    [InlineData("numeric(10,2)", "numeric(14,4)")]                    // scale change
    [InlineData("numeric(10,2)", "numeric(8,2)")]                     // precision decrease
    [InlineData("timestamp(6) with time zone", "timestamp(3) with time zone")]
    [InlineData("timestamp with time zone", "timestamp(3) without time zone")]
    [InlineData("integer", "bigint")]
    public void Analyze_ChangeOutsideTheCitation_ReportsError(string oldType, string newType)
    {
        MigrationInfo migration = Build.Migration(
            "007_Change",
            [Build.AlterColumnType("Users", "Col", typeof(string), typeof(string), oldType, newType)]);

        Assert.Single(_rule.Analyze(migration, Build.PostgreSql()));
    }

    [Theory]
    // Measured: PostgreSQL skips the rewrite when the time zone of the session is UTC, and only then.
    [InlineData("timestamp with time zone", "timestamp without time zone")]
    [InlineData("timestamp without time zone", "timestamptz")]
    [InlineData("timestamptz(3)", "timestamp(6)")]
    [InlineData("timestamptz", "timestamp(6)")]
    public void Analyze_TimestampWithAndWithoutTimeZone_OnPostgreSql_ReportsWarning(string oldType, string newType)
    {
        MigrationInfo migration = Build.Migration(
            "011_TimeZone",
            [Build.AlterColumnType("Users", "At", typeof(DateTime), typeof(DateTime), oldType, newType)]);

        Diagnostic diagnostic = Assert.Single(_rule.Analyze(migration, Build.PostgreSql()));

        Assert.Equal(Severity.Warning, diagnostic.Severity);
        Assert.Contains("unless the time zone of the session is UTC", diagnostic.Message);
        Assert.Contains("SET LOCAL TIME ZONE", diagnostic.Message);
    }

    [Theory]
    [InlineData("integer", "integer")]
    [InlineData("integer", "INTEGER")]
    [InlineData("int", "int")]
    public void Analyze_OnlyTheClrTypeChanges_IsSilent(string oldType, string newType)
    {
        // An int property that becomes an enum: the column stays as it is.
        MigrationInfo migration = Build.Migration(
            "012_Enum",
            [Build.AlterColumnType("Orders", "Status", typeof(int), typeof(DayOfWeek), oldType, newType)]);

        Assert.Empty(_rule.Analyze(migration, Build.PostgreSql()));
        Assert.Empty(_rule.Analyze(migration, Build.MySql()));
    }

    [Theory]
    [InlineData("int", "integer")]
    [InlineData("int4", "integer")]
    [InlineData("bigint", "int8")]
    [InlineData("int2", "smallint")]
    [InlineData("bool", "boolean")]
    [InlineData("float8", "double precision")]
    [InlineData("float4", "real")]
    [InlineData("varchar(50)", "character varying(50)")]
    public void Analyze_AnotherNameOfTheSameType_OnPostgreSql_IsSilent(string oldType, string newType)
    {
        MigrationInfo migration = Build.Migration(
            "014_Alias",
            [Build.AlterColumnType("Orders", "Value", typeof(object), typeof(object), oldType, newType)]);

        Assert.Empty(_rule.Analyze(migration, Build.PostgreSql()));
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("integer", null)]
    public void Analyze_ClrTypeChangesAndAColumnTypeIsMissing_ReportsError(string? oldType, string? newType)
    {
        MigrationInfo migration = Build.Migration(
            "013_Unknown",
            [Build.AlterColumnType("Orders", "Status", typeof(int), typeof(long), oldType, newType)]);

        Assert.Equal(Severity.Error, Assert.Single(_rule.Analyze(migration, Build.PostgreSql())).Severity);
    }

    // Without a type the provider chooses one. Migrations often name only the old one.
    public static TheoryData<AnalysisContext, AlterColumnOperation, Severity?> WithoutAType => new()
    {
        // From the corpus: only the default value, only NOT NULL, a longer and a shorter text.
        { Build.PostgreSql(), Alter<bool>(oldType: "boolean"), null },
        { Build.MySql(), Alter<bool>(oldType: "tinyint(1)"), null },
        { Build.PostgreSql(), Alter<Guid>(oldType: "uuid"), null },
        { Build.PostgreSql(), Alter<string>(oldType: "character varying(10)", oldLength: 10, length: 10), null },
        { Build.PostgreSql(), Alter<string>(oldType: "character varying(100)", oldLength: 100, length: 152), null },
        { Build.PostgreSql(), Alter<string>(oldType: "character varying(20)", oldLength: 20, length: 10), Severity.Error },
        { Build.PostgreSql(), Alter<string>(oldType: "text", length: 250), Severity.Error },

        // The type was set by hand before, so the default is another one.
        { Build.PostgreSql(), Alter<string>(oldType: "jsonb"), Severity.Error },
        { Build.PostgreSql(), Alter<decimal>(oldType: "money"), Severity.Error },

        // No type at all: the length decides.
        { Build.PostgreSql(), Alter<string>(oldLength: 100, length: 50), Severity.Error },
        { Build.PostgreSql(), Alter<string>(oldLength: 50, length: 100), null },
        { Build.MySql(), Alter<string>(oldLength: 50, length: 100), Severity.Error },
        { Build.MySql(), Alter<string>(oldLength: 40, length: 60), null },

        // Nobody can tell the type of one side.
        { Build.PostgreSql(), Alter<DateTime>(oldType: "timestamp without time zone"), Severity.Warning },
        { Build.MySql(), Alter<DateTimeOffset>(oldType: "datetime(6)"), Severity.Warning },
        // Pomelo and Oracle write varchar(255) for a key or an index, and longtext for any other column.
        { Build.MySql(), Alter<string>(oldType: "longtext"), Severity.Warning },
        { Build.MySql(), Alter<string>(oldType: "varchar(100) CHARACTER SET utf8mb4", oldLength: 100, length: 100), Severity.Warning },
        { Build.MySql(), Alter<string>(oldType: "varchar(100) COLLATE utf8mb4_bin", oldLength: 100, length: 100), Severity.Warning },

        // Nothing says that the type changes.
        { Build.PostgreSql(), Alter<DateTime>(), null },
        { Build.PostgreSql(), Alter<string>(), null },
    };

    [Theory]
    [MemberData(nameof(WithoutAType))]
    public void Analyze_AColumnTypeIsMissing_UsesTheDefaultOfTheProvider(
        AnalysisContext context, AlterColumnOperation alter, Severity? expected)
    {
        MigrationInfo migration = Build.Migration("015_NoType", [alter]);

        Assert.Equal(expected, _rule.Analyze(migration, context).SingleOrDefault()?.Severity);
    }

    [Fact]
    public void Analyze_TypeCannotBeTold_SaysSoInsteadOfTheReasonOfTheProvider()
    {
        MigrationInfo migration = Build.Migration("016_NoType", [Alter<DateTime>(oldType: "timestamp without time zone")]);

        Diagnostic diagnostic = Assert.Single(_rule.Analyze(migration, Build.PostgreSql()));

        Assert.Contains("does not name the column type", diagnostic.Message);
        Assert.DoesNotContain("time zone of the session", diagnostic.Message);
    }

    private static AlterColumnOperation Alter<T>(string? oldType = null, int? oldLength = null, int? length = null) => new()
    {
        Table = "Users",
        Name = "Value",
        ClrType = typeof(T),
        MaxLength = length,
        OldColumn = new AddColumnOperation { ClrType = typeof(T), ColumnType = oldType, MaxLength = oldLength },
    };

    [Fact]
    public void Analyze_IntToBigint_OnMySql_ReportsError()
    {
        // "Changing the column data type ... is only supported with ALGORITHM=COPY", no concurrent DML.
        MigrationInfo migration = Build.Migration(
            "008_Widen",
            [Build.AlterColumnType("Orders", "Id", typeof(int), typeof(long), "int", "bigint")]);

        Diagnostic diagnostic = Assert.Single(_rule.Analyze(migration, Build.MySql()));

        Assert.Equal(Severity.Error, diagnostic.Severity);
        Assert.Contains("ALGORITHM=COPY", diagnostic.SafeAlternative);
    }

    [Theory]
    // Same length-byte class under every charset multiplier (1-4 B/char) -> in-place, no rewrite.
    [InlineData("varchar(40)", "varchar(60)")]     // 40*4=160, 60*4=240, both <=255
    [InlineData("varchar(100)", "varchar(120)")]   // cross to 2-byte together at m=3 (300/360)
    [InlineData("varchar(300)", "varchar(400)")]   // both already 2-byte for every m
    public void Analyze_VarcharWideningSameByteClass_OnMySql_IsSilent(string oldType, string newType)
    {
        MigrationInfo migration = Build.Migration(
            "009_Widen",
            [Build.AlterColumnType("Users", "Label", typeof(string), typeof(string), oldType, newType)]);

        Assert.Empty(_rule.Analyze(migration, Build.MySql()));
    }

    [Theory]
    // Crosses the 255/256-byte length-prefix boundary under some charset, or shrinks -> COPY.
    [InlineData("varchar(63)", "varchar(64)")]     // 64*4=256 crosses at utf8mb4
    [InlineData("varchar(80)", "varchar(90)")]     // 80*3=240 vs 90*3=270 crosses at m=3
    [InlineData("varchar(255)", "varchar(256)")]   // crosses at m=1
    [InlineData("varchar(100)", "varchar(50)")]    // shrink
    public void Analyze_VarcharChangeCrossingByteClass_OnMySql_ReportsError(string oldType, string newType)
    {
        MigrationInfo migration = Build.Migration(
            "010_Widen",
            [Build.AlterColumnType("Users", "Label", typeof(string), typeof(string), oldType, newType)]);

        Assert.Single(_rule.Analyze(migration, Build.MySql()));
    }

    [Fact]
    public void Analyze_OnUnknownProvider_IsSilent()
    {
        MigrationInfo migration = Build.Migration(
            "004_Widen",
            [Build.AlterColumnType("Orders", "Id", typeof(int), typeof(long), "integer", "bigint")]);

        Assert.Empty(_rule.Analyze(migration, Build.UnknownProvider()));
    }

    [Fact]
    public void Analyze_SetNotNullWithoutTypeChange_IsSilent()
    {
        MigrationInfo migration = Build.Migration("005_NotNull", [Build.SetNotNull("Users", "Email")]);

        Assert.Empty(_rule.Analyze(migration, Build.PostgreSql()));
    }
}
