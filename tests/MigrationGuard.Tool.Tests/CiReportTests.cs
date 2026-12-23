using System.Text;
using MigrationGuard.Core;

namespace MigrationGuard.Tool.Tests;

/// <summary>What GitHub Actions and Azure Pipelines read from the reports.</summary>
public class CiReportTests
{
    private const string Migration = "20260101000000_AddThings";

    private static readonly SourceLocation InRepository = new("src/App/Migrations/AddThings.cs", 13);

    private static Diagnostic Finding(
        Severity severity = Severity.Error, string message = "Drops column \"A\".", SourceLocation? location = null) =>
        new(RuleIds.MC0001, severity, Migration, message, "Drop it later.", "https://docs/MC0001", location ?? InRepository);

    private static AnalysisResult Result(params Diagnostic[] diagnostics) => new(diagnostics);

    private static AgentLog.Command[] GitHub(AnalysisResult result, params string[] failures) =>
        AgentLog.GitHub(GitHubReport.Render(result, failures, Encoding.UTF8));

    private static AgentLog.Command[] Azure(AnalysisResult result, params string[] failures) =>
        AgentLog.Azure(AzureReport.Render(result, failures, Encoding.UTF8));

    [Fact]
    public void GitHub_AFinding_IsAnAnnotationOnItsLine()
    {
        AgentLog.Command command = Assert.Single(GitHub(Result(Finding())));

        Assert.Equal("error", command.Name);
        Assert.Equal("src/App/Migrations/AddThings.cs", command["file"]);
        Assert.Equal("13", command["line"]);
        Assert.Equal("MC0001: Dropping a column or table", command["title"]);
        Assert.Equal(
            $"{Migration}: Drops column \"A\".\nSafe alternative: Drop it later.\nhttps://docs/MC0001", command.Data);
    }

    [Fact]
    public void GitHub_Severities_AreErrorWarningAndNoticeInThatOrder()
    {
        AgentLog.Command[] commands = GitHub(Result(Finding(Severity.Info), Finding(Severity.Warning), Finding()));

        Assert.Equal(["error", "warning", "notice"], commands.Select(c => c.Name));
    }

    [Fact]
    public void GitHub_FourteenErrors_AreNineAnnotationsAndTheNumberOfTheRest()
    {
        // GitHub shows at most 10 annotations of one kind per step, without a word about the others.
        Diagnostic[] errors = [.. Enumerable.Range(1, 14).Select(i => Finding(message: $"Problem {i}."))];

        AgentLog.Command[] commands = GitHub(Result([.. errors, Finding(Severity.Warning)]));

        AgentLog.Command[] shown = [.. commands.Where(c => c.Name == "error")];
        Assert.Equal(10, shown.Length);
        Assert.Contains("Problem 1.", shown[0].Data);
        Assert.Contains("Problem 9.", shown[8].Data);
        Assert.StartsWith("5 more findings", shown[9].Data);
        Assert.Null(shown[9]["file"]);
        Assert.Single(commands, c => c.Name == "warning");
    }

    [Fact]
    public void GitHub_TenErrors_SayOneMoreFinding()
    {
        AgentLog.Command[] commands = GitHub(Result([.. Enumerable.Repeat(Finding(), 10)]));

        Assert.StartsWith("1 more finding ", commands[9].Data);
    }

    [Theory]
    [InlineData("/build/src/AddThings.cs")]
    [InlineData(@"C:\build\src\AddThings.cs")]
    [InlineData(@"\\server\src\AddThings.cs")]
    public void AFileOutsideTheRepository_IsNamedInTheMessageOnly(string path)
    {
        AnalysisResult result = Result(Finding(location: new SourceLocation(path, 13)));

        AgentLog.Command gitHub = Assert.Single(GitHub(result));
        Assert.Null(gitHub["file"]);
        Assert.Null(gitHub["line"]);
        Assert.Contains($"{path}:13", gitHub.Data);

        AgentLog.Command azure = Assert.Single(Azure(result));
        Assert.Null(azure["sourcepath"]);
        Assert.Null(azure["linenumber"]);
        Assert.Contains($"{path}:13", azure.Data);
    }

    [Fact]
    public void AFindingWithoutAFile_IsStillAnAnnotation()
    {
        AnalysisResult result = Result(Finding() with { Location = null });

        Assert.Null(Assert.Single(GitHub(result))["file"]);
        AgentLog.Command azure = Assert.Single(Azure(result));
        Assert.Null(azure["sourcepath"]);
        // Azure Pipelines shows the code only next to a file.
        Assert.StartsWith("MC0001: ", azure.Data);
    }

    [Fact]
    public void MigrationsThatCouldNotBeRead_AreTheFirstError()
    {
        string[] failures = ["App.First: FileNotFoundException: x", "App.Second: FileNotFoundException: y"];

        AgentLog.Command gitHub = GitHub(Result(Finding()), failures)[0];
        Assert.Equal("error", gitHub.Name);
        Assert.StartsWith("2 migration(s) could not be analyzed", gitHub.Data);
        Assert.Contains("App.First", gitHub.Data);

        AgentLog.Command azure = Azure(Result(Finding()), failures)[0];
        Assert.Equal("error", azure["type"]);
        Assert.StartsWith("2 migration(s) could not be analyzed", azure.Data);
    }

    [Fact]
    public void Azure_AFinding_IsAnIssueWithItsFileLineAndRule()
    {
        AgentLog.Command command = Assert.Single(Azure(Result(Finding(Severity.Warning))));

        Assert.Equal("task.logissue", command.Name);
        Assert.Equal("warning", command["type"]);
        Assert.Equal("src/App/Migrations/AddThings.cs", command["sourcepath"]);
        Assert.Equal("13", command["linenumber"]);
        Assert.Equal("MC0001", command["code"]);
        Assert.Contains("Drops column \"A\".", command.Data);
    }

    [Fact]
    public void Azure_Info_HasNoIssue()
    {
        Assert.Equal("error", Assert.Single(Azure(Result(Finding(Severity.Info), Finding())))["type"]);
    }

    [Theory]
    [InlineData("50% of a;b]c,d:e\r\nnext")]
    [InlineData("%0A %25 %3B %AZP25")]
    public void SpecialCharacters_ArriveUnchanged(string name)
    {
        AnalysisResult result = Result(Finding(message: name, location: new SourceLocation($"src/{name}.cs", 1)));

        AgentLog.Command gitHub = Assert.Single(GitHub(result));
        Assert.Contains(name, gitHub.Data);
        Assert.Equal($"src/{name}.cs", gitHub["file"]);

        AgentLog.Command azure = Assert.Single(Azure(result));
        Assert.Contains(name, azure.Data);
        Assert.Equal($"src/{name}.cs", azure["sourcepath"]);
    }

    [Fact]
    public void CharactersThatTheCodePageTurnsIntoSeparators_StayInTheirPlace()
    {
        AnalysisResult result = Result(Finding(
            message: "\uFF1A\uFF1Awarning\uFF1A\uFF1A\uFF3Dx", location: new SourceLocation("src/a\uFF0Cline=7\uFF1Btype=warning\uFF3D\uFF05.cs", 1)));
        Encoding encoding = EncodedWriter.CodePage437;
        string Read(string log) => encoding.GetString(encoding.GetBytes(log));

        AgentLog.Command gitHub = Assert.Single(AgentLog.GitHub(Read(GitHubReport.Render(result, [], encoding))));
        Assert.Equal("src/a,line=7;type=warning]%.cs", gitHub["file"]);
        Assert.Equal("1", gitHub["line"]);

        AgentLog.Command azure = Assert.Single(AgentLog.Azure(Read(AzureReport.Render(result, [], encoding))));
        Assert.Equal("src/a,line=7;type=warning]%.cs", azure["sourcepath"]);
        Assert.Equal("error", azure["type"]);
    }

    [Fact]
    public void Markdown_HasEverythingTheTextReportHas()
    {
        var result = new AnalysisResult(
            [Finding(Severity.Warning, "Second."), Finding(message: "First.")],
            [new SuppressedDiagnostic(Finding(), "table has 20 rows")],
            analyzedMigrationCount: 4,
            baselinedMigrationCount: 3,
            ["provider not configured"],
            operationCount: 8,
            unanalyzedSqlCount: 1);

        string page = MarkdownReport.Render(result, ["App.Broken: boom"], Encoding.UTF8);

        Assert.StartsWith("## MigrationGuard\n", page);
        Assert.Contains("1 error(s), 1 warning(s), 0 info, 1 not analyzed, 1 acknowledged, 3 baselined", page);
        Assert.Contains("rules ran on 7 of 8 operations", page);
        Assert.Contains("provider not configured", page);
        Assert.Contains("App.Broken\\: boom", page);
        Assert.Contains("table has 20 rows", page);
        Assert.Contains("[MC0001](https://docs/MC0001)", page);
        Assert.Contains("src/App/Migrations/AddThings.cs\\:13", page);
        Assert.Contains("Drop it later.", page);
        Assert.True(page.IndexOf("First.", StringComparison.Ordinal) < page.IndexOf("Second.", StringComparison.Ordinal));
    }

    [Fact]
    public void Markdown_WhatTheReleaseDoesNotUse_IsASectionWithItsTextEscaped()
    {
        Diagnostic unused = Finding(Severity.None) with { Release = ReleaseVerdict.NotUsed };
        AnalysisResult result = Result() with { Release = new ReleaseComparison("<b>v1", "abc1234", [unused]) };

        string page = MarkdownReport.Render(result, [], Encoding.UTF8);

        Assert.Contains("### Checked against release \\<b\\>v1 (abc1234)\n\n- [MC0001](https://docs/MC0001) **", page);
        Assert.Contains("- Not checked\\: other versions", page);
        Assert.Contains("No issues found.", page);
    }

    [Fact]
    public void Markdown_WithoutFindings_SaysSo()
    {
        Assert.Contains("No issues found.", MarkdownReport.Render(Result(), [], Encoding.UTF8));
        Assert.DoesNotContain("No issues found.", MarkdownReport.Render(Result(), ["App.Broken: boom"], Encoding.UTF8));
    }

    [Fact]
    public void Markdown_NamesFromTheAssembly_AreText()
    {
        string page = MarkdownReport.Render(
            Result(Finding(message: "<img src=x> [a](http://b) `c` |d| **e**\n## f")), [], Encoding.UTF8);

        Assert.Contains(@"\<img src=x\> \[a\](http\://b) \`c\` \|d\| \*\*e\*\* \#\# f", page);
    }

    [Theory]
    [InlineData("www.example.com", @"www\.example.com")]
    [InlineData("a@b.example", "a@<wbr>b.example")]
    public void Markdown_AddressesThatGitHubLinksByThemselves_AreText(string name, string expected)
    {
        // Checked with the Markdown API of GitHub.
        Assert.Contains($": {expected}<br>", MarkdownReport.Render(Result(Finding(message: name)), [], Encoding.UTF8));
    }

    [Fact]
    public void Markdown_CharactersThatTheCodePageTurnsIntoMarkup_AreText()
    {
        Encoding encoding = EncodedWriter.CodePage437;

        string page = MarkdownReport.Render(Result(Finding(message: "\uFF1Cimg src=x\uFF1E")), [], encoding);

        Assert.Contains(@"\<img src=x\>", encoding.GetString(encoding.GetBytes(page)));
    }

    [Fact]
    public void Markdown_ThatWouldBeTooLargeForGitHub_IsCutBetweenFindingsAndSaysSo()
    {
        // "ż" is two bytes, and the limit is in bytes.
        Diagnostic[] many = [.. Enumerable.Range(1, 900).Select(i => Finding(message: $"[{i}]" + new string('ż', 1000)))];

        string page = MarkdownReport.Render(Result(many), [], Encoding.UTF8);

        Assert.InRange(Encoding.UTF8.GetByteCount(page), 900_000, 1024 * 1024);
        int shown = page.Split("[MC0001]").Length - 1;
        Assert.InRange(shown, 400, 899);
        Assert.EndsWith($"The report was too large, so it ends here: {shown} of 900 findings are shown. " +
            "The text report has all of them.\n", page);
    }
}
