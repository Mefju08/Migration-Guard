using System.Text.Json;
using MigrationGuard.Core;
using MigrationGuard.ReleaseFixtures;
using MigrationGuard.Tool.Tests;

namespace MigrationGuard.Testing.Tests;

/// <summary>MC0019 where the models are read in the process of the test. This file is compiled for EF Core 8 and 11.</summary>
public sealed class RequiredColumnLeftBehindTests : IDisposable
{
    private static readonly string Version = typeof(ExpandContext).Assembly.GetName().Name!.Split('.')[^1];

    private readonly string _baseline = Path.Combine(Path.GetTempPath(), $"mg-{Guid.NewGuid():N}.json");

    public void Dispose() => File.Delete(_baseline);

    [Theory]
    [InlineData("StopUsingBio", "NOT NULL without a default")]
    [InlineData("StopUsingMotto", "now allows NULL")]
    public void LeftBehind_Throws(string judged, string reason)
    {
        MigrationGuardException thrown = Assert.Throws<MigrationGuardException>(() => MigrationCheck.Assert<ExpandContext>(Only(judged)));

        Assert.Equal(RuleIds.MC0019, Assert.Single(thrown.Diagnostics).RuleId);
        Assert.Contains(reason, thrown.Message);
    }

    [Fact]
    public void DefaultSinceTheColumnWasAdded_Passes() => MigrationCheck.Assert<ExpandContext>(Only("StopUsingPhone"));

    [Fact]
    public void TurnedOff_Passes() => MigrationCheck.Assert<ExpandContext>(o =>
    {
        Only("StopUsingBio")(o);
        o.Severity(RuleIds.MC0019, Severity.None);
    });

    private Action<MigrationGuardOptions> Only(string judged) => o =>
    {
        string judgedId = ReleaseFixture.Id(Version, "Expand", judged);
        File.WriteAllText(_baseline, JsonSerializer.Serialize(ReleaseFixture.Ids(Version, "Expand").Where(id => id != judgedId)));
        o.Provider = DbProvider.PostgreSql(18);
        o.Baseline = _baseline;
    };
}
