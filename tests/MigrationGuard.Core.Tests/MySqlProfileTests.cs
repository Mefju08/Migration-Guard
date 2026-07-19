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
    public void ColumnTypeChangeRequiresRewrite_VarcharWideningSameByteClass_IsFalse(string oldType, string newType)
    {
        Assert.False(new MySqlProfile(8).ColumnTypeChangeRequiresRewrite(oldType, newType));
    }

    [Theory]
    // Crosses the 255/256-byte boundary under some charset multiplier, or narrows.
    [InlineData("varchar(63)", "varchar(64)")]     // 64*4 = 256 crosses at utf8mb4
    [InlineData("varchar(80)", "varchar(90)")]     // 240 vs 270 crosses at m=3
    [InlineData("varchar(255)", "varchar(256)")]   // crosses at m=1
    [InlineData("varchar(100)", "varchar(50)")]    // narrowing
    public void ColumnTypeChangeRequiresRewrite_VarcharCrossingByteClassOrShrinking_IsTrue(string oldType, string newType)
    {
        Assert.True(new MySqlProfile(8).ColumnTypeChangeRequiresRewrite(oldType, newType));
    }

    [Theory]
    [InlineData("int", "bigint")]                  // non-varchar
    [InlineData("varchar(50)", "text")]            // cross-type
    [InlineData(null, "varchar(50)")]              // unparseable
    [InlineData("varchar(50) character set utf8mb4", "varchar(100)")]  // charset suffix -> conservative
    [InlineData("varchar(-200)", "varchar(300)")]                      // signed modifier -> parse fails -> conservative
    public void ColumnTypeChangeRequiresRewrite_NonVarcharOrUnparseable_IsTrue(string? oldType, string? newType)
    {
        Assert.True(new MySqlProfile(8).ColumnTypeChangeRequiresRewrite(oldType, newType));
    }

    [Fact]
    public void AddNotNullColumnWithDefault_Version8_IsAnalyzedButNeverRewrites()
    {
        var profile = new MySqlProfile(8);

        Assert.True(profile.AnalyzesAddNotNullColumnWithDefault);
        Assert.False(profile.AddNotNullColumnWithDefaultRewrites(defaultIsConstant: true));
    }

    [Fact]
    public void AddNotNullColumnWithDefault_Version7_IsNotAnalyzed()
    {
        // Pre-8.0 ADD COLUMN behavior is not verified here — the rule must not run at all.
        Assert.False(new MySqlProfile(7).AnalyzesAddNotNullColumnWithDefault);
    }
}
