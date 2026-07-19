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
    [InlineData("timestamp with time zone", "timestamp without time zone")]
    [InlineData("integer", "bigint")]
    public void Analyze_ChangeOutsideTheCitation_ReportsError(string oldType, string newType)
    {
        MigrationInfo migration = Build.Migration(
            "007_Change",
            [Build.AlterColumnType("Users", "Col", typeof(string), typeof(string), oldType, newType)]);

        Assert.Single(_rule.Analyze(migration, Build.PostgreSql()));
    }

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
