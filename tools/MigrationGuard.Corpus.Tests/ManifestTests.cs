using System.Text.RegularExpressions;

namespace MigrationGuard.Corpus.Tests;

/// <summary>corpus/run/project.sh puts the texts of the manifest into commands, so their form is checked here.</summary>
public partial class ManifestTests
{
    private static readonly Manifest Manifest =
        Manifest.Load(Path.Combine(Built.Repository, "corpus", "manifest.json"));

    [Fact]
    public void EveryProject_IsPinnedAndHasALicense()
    {
        Assert.All(Manifest.Projects, project =>
        {
            Assert.Matches(@"\A[A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+\z", project.Name);
            Assert.Matches(@"\A[0-9a-f]{40}\z", project.Commit);
            Assert.NotEmpty(project.License);
            Assert.Contains(project.Sdk, Manifest.Images.Keys);
        });
        Assert.Equal(Manifest.Projects.Count, Manifest.Projects.Select(p => p.DirectoryName).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.All(Manifest.Images.Values, image => Assert.Matches(@"@sha256:[0-9a-f]{64}\z", image));
    }

    [Fact]
    public void EveryProject_HasAStatus_AndAnExcludedOneAReason() =>
        Assert.All(Manifest.Projects, project =>
        {
            Assert.Contains(project.Status, new[] { "included", "reserve", "excluded" });
            Assert.True(project.Status != "excluded" || project.Note is { Length: > 0 }, project.Name);
        });

    [Fact]
    public void EveryAdditionalHost_HasAReason() =>
        Assert.All(Manifest.Projects.SelectMany(project => project.Hosts), host =>
        {
            Assert.Matches(@"\A([a-z0-9-]+\.)+[a-z][a-z0-9-]*\z", host.Key);
            Assert.NotEmpty(host.Value);
        });

    [Fact]
    public void EveryTarget_SaysWhatToBuildAndAnalyze() =>
        Assert.All(Manifest.Projects, project =>
        {
            Assert.NotEmpty(project.Targets);
            Assert.All(project.Targets, target =>
            {
                Assert.Matches(@"\A[A-Za-z0-9_.-]+(/[A-Za-z0-9_.-]+)*\.csproj\z", target.Project);
                Assert.DoesNotContain("..", target.Project);
                Assert.Matches(@"\Anet[0-9]+\.0\z", target.Framework);
                Assert.NotEmpty(target.Contexts);
                Assert.All(target.Contexts, context =>
                {
                    Assert.Matches(@"\A[A-Za-z0-9_.]+\z", context.Name);
                    Assert.Contains(context.Engine, new[] { "postgresql", "sqlserver", "mysql" });
                });
            });
        });
}
