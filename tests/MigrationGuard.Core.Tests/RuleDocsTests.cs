namespace MigrationGuard.Core.Tests;

public class RuleDocsTests
{
    private static string RepositoryRoot()
    {
        string testDir = Path.GetDirectoryName(typeof(RuleDocsTests).Assembly.Location)!;
        // <root>/tests/MigrationGuard.Core.Tests/bin/<config>/net8.0
        return Path.GetFullPath(Path.Combine(testDir, "..", "..", "..", "..", ".."));
    }

    [Fact]
    public void EveryRule_HasADocsPage()
    {
        string rulesDir = Path.Combine(RepositoryRoot(), "docs", "rules");

        string[] missing = MigrationAnalyzer.DefaultRules()
            .Select(rule => rule.Id)
            .Where(id => !File.Exists(Path.Combine(rulesDir, $"{id}.md")))
            .ToArray();

        Assert.Empty(missing);
    }

    [Fact]
    public void Link_PointsAtTheRulePageInThisRepository()
    {
        string link = RuleDocs.Link(RuleIds.MC0003);

        Assert.StartsWith(RuleDocs.RepositoryUrl, link, StringComparison.Ordinal);
        Assert.EndsWith("/docs/rules/MC0003.md", link, StringComparison.Ordinal);
    }

    [Fact]
    public void Link_UsesTheRepositoryThatActuallyHostsTheDocs()
    {
        // The docs: line of every diagnostic is only useful if it resolves; this pins the repo name and
        // branch so a rename cannot silently turn every link into a 404.
        Assert.Equal("https://github.com/Mefju08/Migration-Analyzer", RuleDocs.RepositoryUrl);
        Assert.Contains("/blob/master/", RuleDocs.Link(RuleIds.MC0001));
    }
}
