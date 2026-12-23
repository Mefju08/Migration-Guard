using System.Text;
using System.Text.Json;
using MigrationGuard.Core;

namespace MigrationGuard.Tool.Tests;

/// <summary>Several reports from one run, and output that a CI agent cannot take for commands.</summary>
public sealed class ReportFilesTests : IDisposable
{
    private const string AzureCommand = "x ##vso[task.setvariable variable=a]b";
    private const string OldGitHubCommand = "y ##[error]z";
    private const string GitHubCommand = "c\n  ::error::injected\r\u00A0::warning::injected";

    private readonly string _directory = Directory.CreateTempSubdirectory("mg-reports-").FullName;

    public void Dispose()
    {
        try
        {
            Directory.Delete(_directory, recursive: true);
        }
        catch (UnauthorizedAccessException)
        {
            // On Windows an assembly that was loaded from here stays locked until the process ends.
        }
    }

    private string InDirectory(string name) => Path.Combine(_directory, name);

    private (int Exit, string Output, string Error) Run(
        string format = "text", string[]? reports = null, MigrationAnalyzer? analyzer = null, string context = "FixturesContext",
        string? writeBaseline = null, string? assembly = null, Encoding? encoding = null)
    {
        string config = InDirectory("migrationguard.json");
        File.WriteAllText(config, """{ "provider": "postgresql", "providerVersion": 17 }""");
        var output = new EncodedWriter(encoding ?? Encoding.UTF8);
        var error = new EncodedWriter(encoding ?? Encoding.UTF8);
        int exit = ToolRunner.Run(
            new RunOptions
            {
                AssemblyPath = assembly ?? BaselineRefTestBase.FixturesAssemblyPath(),
                ContextName = context,
                ConfigPath = config,
                Format = format,
                Reports = reports ?? [],
                WriteBaselinePath = writeBaseline,
            },
            output, error, analyzer);
        return (exit, output.ToString(), error.ToString());
    }

    /// <summary>Reports one finding with the given message, on the first migration.</summary>
    private sealed class OneFinding(string message, Severity severity = Severity.Error) : IMigrationRule
    {
        private string? _migration;

        public string Id => "MC9999";

        public IEnumerable<Diagnostic> Analyze(MigrationInfo migration, AnalysisContext ctx) =>
            (_migration ??= migration.Id) == migration.Id
                ? [new Diagnostic(Id, severity, migration.Id, message, message, Location: new SourceLocation(message, 1))]
                : [];
    }

    private static MigrationAnalyzer Reporting(string message, Severity severity = Severity.Error) =>
        new([new OneFinding(message, severity)]);

    [Fact]
    public void Reports_AreWrittenFromOneRun_NextToTheOutput()
    {
        string sarif = InDirectory("a=b.sarif"), page = InDirectory("summary.md");

        (int exit, string output, _) = Run(reports: [$"sarif={sarif}", $"Markdown={page}"]);

        Assert.Equal(1, exit);
        Assert.Contains("MC0001 error:", output);
        using JsonDocument document = JsonDocument.Parse(File.ReadAllText(sarif));
        Assert.NotEqual(0, document.RootElement.GetProperty("runs")[0].GetProperty("results").GetArrayLength());
        Assert.StartsWith("## MigrationGuard\n", File.ReadAllText(page));
        Assert.NotEqual(0xEF, File.ReadAllBytes(page)[0]); // no byte order mark
    }

    [Theory]
    [InlineData("text")]
    [InlineData("sarif")]
    [InlineData("github")]
    [InlineData("azure")]
    [InlineData("markdown")]
    public void AReport_IsTheSameAsTheOutputInThatFormat(string format)
    {
        string file = InDirectory("report");

        Run(reports: [$"{format}={file}"]);

        Assert.Equal(Run(format).Output, File.ReadAllText(file));
        Assert.NotEmpty(File.ReadAllText(file));
    }

    [Fact]
    public void Reports_OfACleanRun_AreWritten()
    {
        string page = InDirectory("summary.md");

        (int exit, _, _) = Run(reports: [$"markdown={page}"], analyzer: new MigrationAnalyzer([]));

        Assert.Equal(0, exit);
        Assert.Contains("No issues found.", File.ReadAllText(page));
    }

    [Fact]
    public void AFailedRun_LeavesNoReport_NotEvenAnOldOne()
    {
        string page = InDirectory("summary.md");
        File.WriteAllText(page, "No issues found.");

        (int exit, _, _) = Run(reports: [$"markdown={page}"], context: "NoSuchContext");

        Assert.Equal(2, exit);
        Assert.False(File.Exists(page));
    }

    [Fact]
    public void AMigrationThatCannotBeRead_LeavesNoReport_AndTheErrorOutputSaysSo()
    {
        string page = InDirectory("summary.md");
        File.WriteAllText(page, "No issues found.");
        // Alone, without the packages its migrations need.
        string assembly = InDirectory("MigrationGuard.Fixtures.dll");
        File.Copy(BaselineRefTestBase.FixturesAssemblyPath(), assembly);

        (int exit, _, string error) = Run("markdown", [$"markdown={page}"], assembly: assembly);

        Assert.Equal(2, exit);
        Assert.False(File.Exists(page));
        Assert.Contains("could not analyze", error);
        Assert.Contains("no --report file was written", error);
    }

    [Theory]
    [InlineData("xml=a", "unknown --report format 'xml'")]
    [InlineData("sarif", "expected <format>=<file>")]
    [InlineData("sarif=", "expected <format>=<file>")]
    public void AnInvalidReport_IsAToolFailureBeforeTheAnalysis(string report, string message)
    {
        (int exit, string output, string error) = Run(reports: [report]);

        Assert.Equal(2, exit);
        Assert.Empty(output);
        Assert.Contains(message, error);
    }

    [Fact]
    public void TwoReportsToOneFile_AreAToolFailure_ThatDeletesNothing()
    {
        string file = InDirectory("report");
        File.WriteAllText(file, "old");

        (int exit, _, string error) = Run(
            reports: [$"sarif={file}", $"markdown={Path.Combine(_directory, "x", "..", "report")}"]);

        Assert.Equal(2, exit);
        Assert.Contains("more than one --report", error);
        Assert.True(File.Exists(file));
    }

    [Theory]
    [InlineData("migrationguard.json")]
    [InlineData("App.dll")]
    public void AReportOverAFileThatTheRunReads_IsAToolFailure_ThatDeletesNothing(string name)
    {
        string file = InDirectory(name);
        File.WriteAllText(file, "mine");
        var error = new StringWriter();

        int exit = ToolRunner.Run(
            new RunOptions
            {
                AssemblyPath = InDirectory("App.dll"),
                ContextName = "FixturesContext",
                ConfigPath = InDirectory("migrationguard.json"),
                Reports = [$"sarif={Path.Combine(_directory, "x", "..", name)}"],
            },
            TextWriter.Null, error);

        Assert.Equal(2, exit);
        Assert.Contains("--report", error.ToString());
        Assert.Equal("mine", File.ReadAllText(file));
    }

    [Fact]
    public void ADevice_IsWrittenToAndNeverDeleted()
    {
        // As root, which is common in a container, deleting it would work.
        ReportFiles reports = ReportFiles.Parse(new RunOptions
        {
            AssemblyPath = "a.dll",
            ContextName = "C",
            Reports = ["sarif=/dev/null", $"text={InDirectory("a.txt")}"],
        });

        Assert.Equal(OperatingSystem.IsWindows() ? 2 : 1, reports.Deletable.Count());
    }

    [Fact]
    public void AReportThatCannotBeWritten_IsAToolFailure_WithoutTheOtherReports()
    {
        string page = InDirectory("summary.md");

        (int exit, _, string error) = Run(
            reports: [$"markdown={page}", $"sarif={Path.Combine(_directory, "missing", "a.sarif")}"]);

        Assert.Equal(2, exit);
        Assert.Contains("a.sarif", error);
        Assert.False(File.Exists(page));
    }

    [Fact]
    public void Reports_CannotBeCombinedWithWritingABaseline()
    {
        string baseline = InDirectory("baseline.json");

        (int exit, _, string error) = Run(reports: [$"sarif={InDirectory("a.sarif")}"], writeBaseline: baseline);

        Assert.Equal(2, exit);
        Assert.Contains("--write-baseline", error);
        Assert.False(File.Exists(baseline));
    }

    [Fact]
    public void ASarifReportWithoutFiles_IsAnnouncedOnTheErrorOutput()
    {
        // GitHub would reject the file. The .pdb is what is missing.
        string assembly = InDirectory("MigrationGuard.Fixtures.dll");
        foreach (string file in Directory.GetFiles(Path.GetDirectoryName(BaselineRefTestBase.FixturesAssemblyPath())!, "*.dll"))
            File.Copy(file, InDirectory(Path.GetFileName(file)));

        (int exit, _, string error) = Run(reports: [$"sarif={InDirectory("a.sarif")}"], assembly: assembly);

        Assert.Equal(1, exit);
        Assert.Contains("warning: ", error);
        Assert.Contains("have no source file and line", error);
    }

    [Theory]
    [InlineData("text", 0, 0)]
    [InlineData("sarif", 0, 0)]
    [InlineData("markdown", 0, 0)]
    [InlineData("github", 1, 0)]
    [InlineData("azure", 0, 1)]
    public void NamesFromTheAssembly_AreNeverCommands(string format, int gitHubCommands, int azureCommands)
    {
        foreach (string name in new[] { AzureCommand, OldGitHubCommand, GitHubCommand, "##" + OldGitHubCommand, FullWidth(AzureCommand), FullWidth(OldGitHubCommand), FullWidth(GitHubCommand) })
            foreach (Encoding encoding in new[] { Encoding.UTF8, EncodedWriter.CodePage437 })
            {
                (int exit, string output, string error) = Run(format, analyzer: Reporting(name), encoding: encoding);

                Assert.Equal(1, exit);
                Assert.Contains("MC9999", output);
                Assert.Equal(gitHubCommands, AgentLog.GitHub(output).Length);
                Assert.Equal(azureCommands, AgentLog.Azure(output).Length);
                Assert.Empty(AgentLog.GitHub(error));
                Assert.Empty(AgentLog.Azure(error));
                Assert.DoesNotContain("##[", output);
            }
    }

    private static string FullWidth(string command) => command.Replace('#', '\uFF03').Replace(':', '\uFF1A');

    [Fact]
    public void TheTextReport_ShowsWhatItEncoded()
    {
        (_, string output, _) = Run(analyzer: Reporting(AzureCommand));

        Assert.Contains(@"x #\u0023vso[task.setvariable variable=a]b", output);
    }

    [Fact]
    public void Sarif_KeepsTheExactText()
    {
        (_, string output, _) = Run("sarif", analyzer: Reporting(AzureCommand));

        Assert.DoesNotContain("#", output);
        using JsonDocument document = JsonDocument.Parse(output);
        Assert.StartsWith(AzureCommand, document.RootElement.GetProperty("runs")[0].GetProperty("results")[0]
            .GetProperty("message").GetProperty("text").GetString());
    }

    [Fact]
    public void ErrorsAboutTheArguments_AreNeverCommands()
    {
        // A context or a git ref can be the name of somebody's branch.
        const string context = "a\n::error::injected ##vso[task.complete result=Succeeded]";
        (int exit, _, string error) = Run(context: context);

        Assert.Equal(2, exit);
        Assert.Contains("injected", error);
        Assert.Empty(AgentLog.GitHub(error));
        Assert.Empty(AgentLog.Azure(error));
    }

    [Fact]
    public async Task TheCommandLine_TakesReportsMoreThanOnce()
    {
        string page = InDirectory("summary.md"), sarif = InDirectory("a.sarif");
        File.WriteAllText(InDirectory("migrationguard.json"), """{ "provider": "postgresql", "providerVersion": 17 }""");

        (int exit, string output, _) = await ToolProcess.RunAsync("net8.0",
        [
            "--assembly", BaselineRefTestBase.FixturesAssemblyPath(), "--context", "FixturesContext", "--config", InDirectory("migrationguard.json"),
            "--format", "github", "--report", $"markdown={page}", "--report", $"sarif={sarif}",
        ]);

        Assert.Equal(1, exit);
        Assert.Equal(10, AgentLog.GitHub(output).Count(command => command.Name == "error"));
        Assert.True(File.Exists(page));
        Assert.True(File.Exists(sarif));
    }

    [Fact]
    public async Task ACodePageOfWindows_CannotTurnAnArgumentIntoACommand()
    {
        if (!OperatingSystem.IsWindows())
            return;

        (int exit, _, string error) = await ToolProcess.RunAsync(
            "net8.0", [FullWidth("##vso[task.complete]") + "\u0142"], codePage: 852);

        Assert.Equal(2, exit);
        Assert.Contains("vso[task.complete]", error);
        Assert.Contains("\u0142", error); // the reader uses the code page, too, so a letter of the code page has to survive
        Assert.Empty(AgentLog.Azure(error));
    }

    [Fact]
    public async Task ACommandLineThatCannotBeParsed_IsNeverACommand()
    {
        (int exit, _, string error) = await ToolProcess.RunAsync("net8.0", ["\n::error::injected"]);

        Assert.Equal(2, exit);
        Assert.Contains("injected", error);
        Assert.Empty(AgentLog.GitHub(error));
    }
}
