using MigrationGuard.Core;
using MigrationGuard.LockLab;

namespace MigrationGuard.Evidence.Tests;

/// <summary>Compares MC0019 and the advice of MC0001 with what two versions of an application could do.</summary>
public sealed class DeploymentTests
{
    public static TheoryData<string> Engines => new(LabEngine.All.Select(engine => engine.Name));

    [Theory]
    [MemberData(nameof(Engines))]
    public void Every_version_is_measured_with_every_provider(string engine)
    {
        string[] builds = engine switch
        {
            "postgresql" => ["8 Npgsql.EntityFrameworkCore.PostgreSQL", "11 Npgsql.EntityFrameworkCore.PostgreSQL"],
            "mysql" => ["8 MySql.EntityFrameworkCore", "8 Pomelo.EntityFrameworkCore.MySql", "11 Microting.EntityFrameworkCore.MySql"],
            _ => ["8 Microsoft.EntityFrameworkCore.SqlServer", "11 Microsoft.EntityFrameworkCore.SqlServer"],
        };

        Assert.Equal(
            LabEngine.Find(engine).Servers.Select(server => server.Version).Distinct()
                .SelectMany(version => builds.Select(build => $"{version} {build}")),
            RunsOn(engine).Select(run => $"{run.Version} {run.EfCoreMajor} {run.Provider}"));
        Assert.All(RunsOn(engine), run => Assert.Equal(
            DeploymentScenario.For(engine).Select(scenario => scenario.Id), run.Scenarios.Select(scenario => scenario.Id)));
    }

    [Theory]
    [MemberData(nameof(Engines))]
    public void The_new_version_cannot_add_rows_without_the_default(string engine) => Assert.All(RunsOn(engine), run =>
    {
        ReleaseResult result = Single(run, DeploymentScenario.LeftAsItIs);
        Assert.StartsWith("error ", result.NewWrites, StringComparison.Ordinal);
        Assert.Equal((ReleaseResult.Works, ReleaseResult.Works), (result.OldWrites, result.NewReads));
    });

    [Theory]
    [MemberData(nameof(Engines))]
    public void The_old_version_cannot_read_the_null(string engine) => Assert.All(RunsOn(engine), run =>
    {
        ReleaseResult result = Single(run, DeploymentScenario.MadeNullable);
        Assert.Equal(ReleaseResult.Works, result.NewWrites);
        Assert.EndsWith("Exception", result.OldReads, StringComparison.Ordinal);
    });

    /// <summary>An Error has to be true for everyone, so not where a setting of the server decides (ADR-006).</summary>
    [Theory]
    [MemberData(nameof(Engines))]
    public void The_severity_is_an_error_only_when_no_setting_changes_the_result(string engine)
    {
        bool dependsOnTheServer = RunsOn(engine).Any(run => run.Scenarios.Any(scenario =>
            scenario.Id == DeploymentScenario.LeftAsItIsWithoutStrictMode && scenario.IsSafe));

        Assert.Equal(dependsOnTheServer ? Severity.Warning : Severity.Error, ProfileOf(engine).InsertWithoutRequiredColumnSeverity);
        Assert.Equal(Severity.Error, ProfileOf(engine).NullInRequiredColumnSeverity);
    }

    [Theory]
    [MemberData(nameof(Engines))]
    public void The_rule_knows_when_the_default_survives(string engine) => Assert.All(RunsOn(engine), run =>
    {
        Assert.True(run.Scenario(DeploymentScenario.DefaultFromAddColumn).IsSafe);
        Assert.Equal(ProfileOf(engine).AlterColumnCanKeepDefault, run.Scenario(DeploymentScenario.AlteredAfterDefault).IsSafe);
    });

    [Fact]
    public void MySql_fills_a_column_of_the_type_enum()
    {
        Assert.All(RunsOn("mysql"), run => Assert.True(run.Scenario(DeploymentScenario.ServerEnum).IsSafe));
        Assert.True(ProfileOf("mysql").HasImplicitDefault("enum('text','other')"));
    }

    [Theory]
    [MemberData(nameof(Engines))]
    public void The_advice_of_MC0001_works_as_two_releases(string engine) => Assert.All(RunsOn(engine), run =>
    {
        Assert.True(run.Scenario(DeploymentScenario.GivenDefault).IsSafe);
        ScenarioResult advice = run.Scenario(DeploymentScenario.TwoReleases);
        Assert.Equal(2, advice.Releases.Count);
        Assert.True(advice.IsSafe);
        Assert.False(run.Scenario(DeploymentScenario.DroppedAtOnce).IsSafe);
    });

    [Theory]
    [MemberData(nameof(Engines))]
    public void The_generated_drop_of_an_index_has_to_stay(string engine) => Assert.All(RunsOn(engine), run =>
    {
        Assert.False(run.Scenario(DeploymentScenario.UniqueIndexKept).IsSafe);
        Assert.True(run.Scenario(DeploymentScenario.UniqueIndexDropped).IsSafe);
    });

    [Theory]
    [MemberData(nameof(Engines))]
    public void A_foreign_key_needs_the_id_of_an_existing_parent(string engine) => Assert.All(RunsOn(engine), run =>
    {
        Assert.StartsWith("error ", Single(run, DeploymentScenario.ForeignKeyKept).NewWrites, StringComparison.Ordinal);
        Assert.Equal(ReleaseResult.RowIsMissing, Single(run, DeploymentScenario.ForeignKeyDropped).OldReads);
        Assert.True(run.Scenario(DeploymentScenario.ForeignKeyWithExistingParent).IsSafe);
    });

    [Fact]
    public void The_page_is_up_to_date() => Assert.Equal(
        DeploymentPage.Render([.. LabEngine.All.Select(engine => EvidenceFiles.ReadDeployments(engine.Name))]),
        File.ReadAllText(EvidenceFiles.DeploymentsPage));

    private static IReadOnlyList<DeploymentRun> RunsOn(string engine)
    {
        IReadOnlyList<DeploymentRun> runs = EvidenceFiles.ReadDeployments(engine).Runs;
        Assert.NotEmpty(runs);
        return runs;
    }

    private static ReleaseResult Single(DeploymentRun run, string scenario) => Assert.Single(run.Scenario(scenario).Releases);

    private static ProviderProfile ProfileOf(string engine)
    {
        LabEngine lab = LabEngine.Find(engine);
        return lab.Profile(lab.Servers[^1], "");
    }
}
