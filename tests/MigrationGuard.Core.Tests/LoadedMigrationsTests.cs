using Microsoft.EntityFrameworkCore.Migrations;
using MigrationGuard.Core.Release;

namespace MigrationGuard.Core.Tests;

/// <summary>History, MC0019 and the comparison with a release share one reading of the migrations and their models.</summary>
public class LoadedMigrationsTests
{
    [Migration("1_Create")]
    private sealed class Create : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.DropTable("Old");
    }

    [Migration("2_Broken")]
    private sealed class Broken : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder) => throw new FileNotFoundException("no script");
    }

    [Migration("3_Next")]
    private sealed class Next : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.DropTable("Next");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void SkippedMigration_IsReadAsHistory(bool isReleased)
    {
        LoadedMigrations loaded = Read(isReleased ? [] : ["1_Create", "2_Broken"], isReleased ? ["1_Create", "2_Broken"] : null);

        Assert.Empty(loaded.Failures);
        Assert.Equal([1, 0, 1], loaded.Migrations.Select(migration => migration.UpOperations.Count));
        Assert.Equal([true, false, true], loaded.Ids.Order().Select(loaded.CanRead));
        Assert.Equal("no script", Assert.Throws<InvalidOperationException>(() => loaded.Get("2_Broken")).Message);
    }

    [Fact]
    public void JudgedMigrationThatCannotBeRead_IsAFailure()
    {
        LoadedMigrations loaded = Read(["1_Create"], releasedIds: null);

        Assert.Equal([typeof(Broken)], loaded.Failures.Select(failure => failure.Migration));
        Assert.Equal(["1_Create", "3_Next"], loaded.Migrations.Select(migration => migration.Id));
    }

    /// <summary>EF Core 9 runs what the release does not have in one transaction, also when the baseline skips a part.</summary>
    [Fact]
    public void SkippedMigration_KnowsItsEfCoreVersion()
    {
        LoadedMigrations loaded = Read(["1_Create", "2_Broken"], releasedIds: []);

        Assert.NotNull(loaded.Get("3_Next").EfCoreVersion);
        Assert.Equal(loaded.Get("3_Next").EfCoreVersion, loaded.Get("1_Create").EfCoreVersion);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Model_IsReadOnceForEverybody(bool canBeRead)
    {
        var read = new List<string>();
        LoadedMigrations loaded = LoadedMigrations.Read(
            [typeof(Create), typeof(Next)], "provider", new HashSet<string> { "1_Create" }, null, type =>
            {
                read.Add(type.Name);
                return canBeRead ? [] : throw new InvalidOperationException("no model");
            });

        foreach (string id in new[] { "1_Create", "3_Next" })
        {
            Record.Exception(() => loaded.ModelOf(id));
            Record.Exception(() => loaded.ModelOf(id));
            Record.Exception(() => loaded.Get(id).ReadTargetModel!());
        }

        Assert.Equal(["Create", "Next"], read);
    }

    private static LoadedMigrations Read(string[] baseline, string[]? releasedIds) =>
        LoadedMigrations.Read(
            [typeof(Next), typeof(Broken), typeof(Create)], "provider", baseline.ToHashSet(), releasedIds?.ToHashSet(), _ => []);
}
