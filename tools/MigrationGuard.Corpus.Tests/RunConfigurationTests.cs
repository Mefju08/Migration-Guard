using MigrationGuard.Core;

namespace MigrationGuard.Corpus.Tests;

public class RunConfigurationTests
{
    [Theory]
    [InlineData("postgresql")]
    [InlineData("mysql")]
    [InlineData("sqlserver")]
    public void EveryConfiguration_IsOneTheToolAccepts(string engine) =>
        Assert.All(RunConfiguration.Of(engine), configuration =>
        {
            MigrationGuardConfiguration config = ConfigLoader.Parse(configuration.ToJson(["Orders", "a \"quoted\" name", "Orders"]));

            Assert.Equal(configuration.LargeTables ? ["Orders", "a \"quoted\" name"] : [], config.LargeTables);
        });

    /// <summary>The repository of a project does not say which edition its database has.</summary>
    [Fact]
    public void SqlServer_IsAnalyzedOnceForEveryEdition()
    {
        Assert.Equal(
            [("enterprise", false), ("enterprise", true), ("standard", false), ("standard", true)],
            RunConfiguration.Of("sqlserver").Select(run => (run.Edition, run.LargeTables)));
        Assert.Equal([(null, false), (null, true)], RunConfiguration.Of("mysql").Select(run => (run.Edition, run.LargeTables)));
    }

    [Fact]
    public void AnEdition_IsWrittenOnlyWhenThereIsOne()
    {
        Assert.Equal("""{"provider":"sqlserver"}""", new RunConfiguration("sqlserver", null, false).ToJson([]));
        Assert.Equal("""{"provider":"sqlserver","edition":"standard"}""", new RunConfiguration("sqlserver", "standard", false).ToJson([]));
    }
}
