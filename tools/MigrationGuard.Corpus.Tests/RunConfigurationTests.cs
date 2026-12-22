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

    [Fact]
    public void AnEdition_IsWrittenOnlyWhenThereIsOne()
    {
        Assert.Equal("""{"provider":"sqlserver"}""", new RunConfiguration("sqlserver", null, false).ToJson([]));
        Assert.Equal("""{"provider":"sqlserver","edition":"standard"}""", new RunConfiguration("sqlserver", "standard", false).ToJson([]));
    }
}
