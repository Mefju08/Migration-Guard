using MigrationGuard.Core.Tests.Support;

namespace MigrationGuard.Core.Tests;

public class MySqlProfileTests
{
    [Fact]
    public void ActiveProvider_IsPomelo()
    {
        var profile = new MySqlProfile(8);

        Assert.Equal("Pomelo.EntityFrameworkCore.MySql", profile.ActiveProvider);
    }

    [Theory]
    // Widening where both sizes stay in the same length-byte class under every charset (1-4 B/char).
    [InlineData("varchar(40)", "varchar(60)")]
    [InlineData("varchar(100)", "varchar(120)")]
    [InlineData("varchar(300)", "varchar(400)")]
    [InlineData("varchar(63)", "varchar(63)")]     // no change
    public void ColumnTypeChangeRewrites_VarcharWideningSameByteClass_IsNone(string oldType, string newType)
    {
        Assert.Equal(RewriteRisk.None, new MySqlProfile(8).ColumnTypeChangeRewrites(oldType, newType));
    }

    [Theory]
    [InlineData("int", "integer")]
    [InlineData("numeric(10,2)", "decimal(10,2)")]
    public void ColumnTypeChangeRewrites_AnotherNameOfTheSameType_IsNone(string oldType, string newType)
    {
        Assert.Equal(RewriteRisk.None, new MySqlProfile(8).ColumnTypeChangeRewrites(oldType, newType));
    }

    [Theory]
    // Crosses the 255/256-byte boundary under some charset multiplier, or narrows.
    [InlineData("varchar(63)", "varchar(64)")]     // 64*4 = 256 crosses at utf8mb4
    [InlineData("varchar(80)", "varchar(90)")]     // 240 vs 270 crosses at m=3
    [InlineData("varchar(255)", "varchar(256)")]   // crosses at m=1
    [InlineData("varchar(100)", "varchar(50)")]    // narrowing
    public void ColumnTypeChangeRewrites_VarcharCrossingByteClassOrShrinking_IsCertain(string oldType, string newType)
    {
        Assert.Equal(RewriteRisk.Certain, new MySqlProfile(8).ColumnTypeChangeRewrites(oldType, newType));
    }

    [Theory]
    [InlineData("int", "bigint")]                  // non-varchar
    [InlineData("varchar(50)", "text")]            // cross-type
    [InlineData(null, "varchar(50)")]              // unparseable
    [InlineData("varchar(50) character set utf8mb4", "varchar(100)")]  // charset suffix -> conservative
    [InlineData("varchar(-200)", "varchar(300)")]                      // signed modifier -> parse fails -> conservative
    public void ColumnTypeChangeRewrites_NonVarcharOrUnparseable_IsCertain(string? oldType, string? newType)
    {
        Assert.Equal(RewriteRisk.Certain, new MySqlProfile(8).ColumnTypeChangeRewrites(oldType, newType));
    }

    [Fact]
    public void AddNotNullColumnWithDefault_Version8_IsAnalyzedButNeverRewrites()
    {
        var profile = new MySqlProfile(8);

        Assert.True(profile.AnalyzesAddNotNullColumnWithDefault);
        Assert.Equal(RewriteRisk.None, profile.AddNotNullColumnWithDefaultRewrites("int", defaultValueSql: null));
        Assert.Equal(RewriteRisk.None, profile.AddNotNullColumnWithDefaultRewrites("datetime(6)", "CURRENT_TIMESTAMP(6)"));
    }

    [Fact]
    public void AddNotNullColumnWithDefault_Version7_IsNotAnalyzed()
    {
        // Pre-8.0 ADD COLUMN behavior is not verified here — the rule must not run at all.
        Assert.False(new MySqlProfile(7).AnalyzesAddNotNullColumnWithDefault);
    }
}
