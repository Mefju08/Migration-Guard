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
        // ref shape so a rename cannot silently turn every link into a 404. The ref is this build's own
        // version tag (releases are tag-driven, so the tag exists for every shipped package).
        Assert.Equal("https://github.com/Mefju08/Migration-Guard", RuleDocs.RepositoryUrl);
        Assert.Matches(@"/blob/v\d+\.\d+\.\d+/docs/rules/MC0001\.md$", RuleDocs.Link(RuleIds.MC0001));
    }

    [Fact]
    public void Title_IsTheHeadingOfTheRulePageWithoutTheSeverity()
    {
        foreach (IMigrationRule rule in MigrationAnalyzer.DefaultRules())
        {
            string heading = File.ReadLines(Path.Combine(RepositoryRoot(), "docs", "rules", $"{rule.Id}.md")).First();
            // "# MC0004 — Making a column NOT NULL (Error on PostgreSQL, ...)" -> "Making a column NOT NULL"
            string expected = heading[$"# {rule.Id} — ".Length..heading.LastIndexOf(" (", StringComparison.Ordinal)]
                .Replace("`", "", StringComparison.Ordinal);

            Assert.Equal(expected, RuleDocs.Title(rule.Id));
            Assert.EndsWith(".", RuleDocs.Summary(rule.Id) ?? "", StringComparison.Ordinal);
        }
    }

    [Fact]
    public void TitleAndSummary_ReadAsPlainSentences()
    {
        Assert.Equal("Creating an index", RuleDocs.Title(RuleIds.MC0003));
        Assert.Equal(
            "Building an index on an existing table can block writes until the build finishes.",
            RuleDocs.Summary(RuleIds.MC0003));
        Assert.Null(RuleDocs.Title("ACME001"));
        Assert.Null(RuleDocs.Summary("ACME001"));
    }
}
