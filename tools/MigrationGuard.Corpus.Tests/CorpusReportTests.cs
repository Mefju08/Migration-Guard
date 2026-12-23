using System.Text.Json;
using MigrationGuard.Core;

namespace MigrationGuard.Corpus.Tests;

/// <summary>The numbers are worked out by hand from made-up results.</summary>
public sealed class CorpusReportTests : IDisposable
{
    private const string Drop = "DropColumnOperation; column=existing; table=existing";
    private const string DropNew = "DropColumnOperation; column=new; table=existing";
    private const string AddDate = "AddColumnOperation; default=now(); table=existing; type=date";

    private readonly string _directory = Directory.CreateTempSubdirectory("corpus-").FullName;

    [Fact]
    public void ARule_HasTheShareThatIsNotTrue_ByFindings_ByIndependentFindings_AndByProject()
    {
        // owner/a: one migration drops three columns, and one finding is false. owner/b: one true finding.
        Save("owner/a",
            Drops("20260101000000_First", Drop, Drop, Drop),
            Drops("20260102000000_Second", DropNew));
        Save("owner/b", Drops("20260101000000_Other", Drop));

        string report = Render(["owner/a", "owner/b"], True("MC0001", Drop), False("MC0001", DropNew));

        // 1 of 5 findings; 1 of 3 independent ones; the median of 25% and 0%.
        Assert.Contains("| MC0001 | postgresql | - | Error | 2 | 5 | 4 | 1 | 0 | 20.0% | 3 | 33.3% | 12.5% | small |", report);
        Assert.Contains($"| [`owner/a`](https://github.com/owner/a/tree/{new string('a', 40)}) | MIT | postgresql | - | 2 | 1 | 4 | 3 | 1 | 0 | 25.0% |", report);
    }

    [Fact]
    public void TwoReadingsThatDisagree_AreUncertain_AndCountAsNotTrue()
    {
        Save("owner/a", Drops("20260101000000_First", Drop));

        string report = Render(["owner/a"], New("MC0001", Drop, Reading.True, Reading.False));

        Assert.Contains("| MC0001 | postgresql | - | Error | 1 | 1 | 0 | 0 | 1 | 100.0% | 1 | 100.0% | 100.0% | small |", report);
        Assert.Contains($"| MC0001 | postgresql | - | `{Drop}` | 1 | Uncertain | because | [source](", report);
    }

    [Theory]
    [InlineData(20, 3, "enough")]
    [InlineData(19, 3, "small")]
    [InlineData(20, 2, "small")]
    public void ASample_IsSmall_BelowTwentyIndependentFindingsOrThreeProjects(int findings, int projects, string expected)
    {
        string[] names = [.. Enumerable.Range(0, projects).Select(i => $"owner/p{i}")];
        for (int p = 0; p < projects; p++)
            Save(names[p], [.. Enumerable.Range(0, findings).Where(i => i % projects == p).Select(i => Drops($"2026010100{i:0000}_M", Drop))]);

        string report = Render(names, True("MC0001", Drop));

        Assert.Contains($"| MC0001 | postgresql | - | Error | {projects} | {findings} | {findings} | 0 | 0 | 0.0% | {findings} | 0.0% | 0.0% | {expected} |", report);
    }

    /// <summary>These two report nothing without large tables, and every other finding is in both runs.</summary>
    [Fact]
    public void EveryRule_IsCountedInOneRun()
    {
        MigrationResult migration = Migration("20260101000000_First", "DropColumnOperation", "AddColumnOperation");
        Finding drop = Finding("MC0001", Severity.Error, migration, 0, Drop);
        Finding add = Finding("MC0011", Severity.Warning, migration, 1, AddDate);
        Save("owner/a", Context("AppDb", "postgresql", [migration],
            new RunResult(null, false, [drop]), new RunResult(null, true, [drop, add])));

        string report = Render(["owner/a"], True("MC0001", Drop), False("MC0011", AddDate));

        Assert.Contains("| MC0001 | postgresql | - | Error | 1 | 1 | 1 |", report);
        Assert.Contains("| MC0011 | postgresql | - | Warning | 1 | 1 | 0 | 1 |", report);
        Assert.Contains("| 1 | 1 | 2 | 1 | 1 | 0 | 50.0% |", report);
    }

    [Fact]
    public void AShapeWithoutAVerdict_StopsTheReport_AndIsListed()
    {
        Save("owner/a", Drops("20260101000000_First", Drop, Drop, DropNew));

        var stopped = Assert.Throws<FormatException>(() => Render(["owner/a"], True("MC0001", DropNew)));

        Assert.StartsWith("1 shape(s) without a verdict", stopped.Message);
        Assert.Contains($"MC0001 | postgresql | - | {Drop} | 2 | https://github.com/owner/a/blob/", stopped.Message);
        Assert.DoesNotContain(DropNew, stopped.Message);
    }

    /// <summary>It would look like a project without findings.</summary>
    [Fact]
    public void AProjectThatWasNotAnalyzed_StopsTheReport()
    {
        Save("owner/a", Drops("20260101000000_First", Drop));

        var stopped = Assert.Throws<FormatException>(() => Render(["owner/a", "owner/b"], True("MC0001", Drop)));

        Assert.Equal("not analyzed: owner/b", stopped.Message);
    }

    [Fact]
    public void RawSql_IsShownByMigrationsAndByOperations()
    {
        MigrationResult[] migrations =
        [
            new("20260101000000_First", null, ["SqlOperation", "SqlOperation", "AddColumnOperation", "AddColumnOperation"], UnanalyzedSql: 1, ForeignKeysOfNewTables: 0),
            Migration("20260102000000_Second", "AddColumnOperation"),
        ];
        Save("owner/a", Context("AppDb", "postgresql", migrations, new RunResult(null, false, []), new RunResult(null, true, [])));

        string report = Render(["owner/a"]);

        Assert.Contains("| `owner/a` | `AppDb` | postgresql | 2 | 50.0% | 5 | 40.0% | 20.0% | 20.0% |", report);
        Assert.Contains("| All |  |  | 2 | 50.0% | 5 | 40.0% | 20.0% | 20.0% |", report);
    }

    [Fact]
    public void ForeignKeysOfNewTables_AreCountedByDatabase()
    {
        MigrationResult[] migrations =
        [
            Migration("20260101000000_First", "CreateTableOperation") with { ForeignKeysOfNewTables = 3 },
            Migration("20260102000000_Second", "AddColumnOperation"),
        ];
        Save("owner/a", Context("AppDb", "postgresql", migrations, new RunResult(null, false, []), new RunResult(null, true, [])));
        Save("owner/b", Drops("20260101000000_Other", Drop));

        Assert.Contains("| postgresql | 1 | 3 | 33.3% | 3 |", Render(["owner/a", "owner/b"], True("MC0001", Drop)));
    }

    [Fact]
    public void AnExample_LinksToTheLine_WithAnEncodedPath()
    {
        Save("owner/a", Drops("20260101000000_Add two columns", Drop));

        string report = Render(["owner/a"], True("MC0001", Drop));

        Assert.Contains($"(https://github.com/owner/a/blob/{new string('a', 40)}/src/20260101000000_Add%20two%20columns.cs#L7)", report);
    }

    /// <summary>A reason can quote a type or the SQL of a project.</summary>
    [Fact]
    public void AReason_IsShownAsItIsWritten()
    {
        Save("owner/a", Drops("20260101000000_First", Drop));

        string report = Render(["owner/a"], True("MC0001", Drop) with { Reason = "AddColumn<int> | [a](b)\nend" });

        Assert.Contains(@"| True | AddColumn\<int\> \| \[a\](b) end |", report);
    }

    [Fact]
    public void TheSameInput_GivesTheSameText()
    {
        Save("owner/a", Drops("20260101000000_First", Drop, DropNew));
        Verdict[] verdicts = [True("MC0001", Drop), False("MC0001", DropNew)];

        Assert.Equal(Render(["owner/a"], verdicts), Render(["owner/a"], [.. verdicts.Reverse()]));
    }

    /// <summary>A person checks it, so everybody has to be able to draw the same one.</summary>
    [Fact]
    public void ASample_IsDrawnFromTheShapes_ByItsSeedOnly()
    {
        string[] shapes = [.. Enumerable.Range(0, 10).Select(i => $"DropColumnOperation; column=c{i}")];
        Save("owner/a", Drops("20260101000000_First", [.. shapes, .. shapes])); // two findings of a shape are one row
        Verdict[] verdicts = [.. shapes.Select(shape => True("MC0001", shape))];

        string first = Sample(verdicts, 4, 1);

        Assert.Contains("seed 1", first);
        Assert.Equal(4, Rows(first).Distinct().Count());
        Assert.All(Rows(first), row => Assert.Matches(@"^\| [1-4] \| MC0001 \| postgresql \| - \| `DropColumnOperation; column=c\d` \| True \| because \| \[source\]\(https://.*\) \|  \|$", row));
        Assert.Equal(first, Sample([.. verdicts.Reverse()], 4, 1));
        Assert.NotEqual(Rows(first), Rows(Sample(verdicts, 4, 2)));
        Assert.Equal(10, Rows(Sample(verdicts, 30, 1)).Distinct().Count());

        string Sample(Verdict[] all, int size, int seed) =>
            CorpusReport.RenderSample(ManifestOf(["owner/a"]), _directory, new Verdicts(all), size, seed);
        static string[] Rows(string page) => [.. page.Split('\n').Where(line => line.Contains("| MC0001 |"))];
    }

    /// <summary>The same reading for both editions is one question for the person who checks it.</summary>
    [Fact]
    public void ASample_HasOneRow_ForEditionsWithTheSameVerdict()
    {
        var (migration, findings) = Drops("20260101000000_First", Drop, DropNew);
        Save("owner/a", Context("AppDb", "sqlserver", [migration],
            [.. new[] { "enterprise", "standard" }.SelectMany(edition => new[] { new RunResult(edition, false, findings), new RunResult(edition, true, findings) })]));
        Verdict same = True("MC0001", Drop) with { Engine = "sqlserver" };
        Verdict differs = True("MC0001", DropNew) with { Engine = "sqlserver" };

        CorpusProject project = ResultCheckTests.NewProject("owner/a") with
        {
            Targets = [new CorpusTarget("src/Data/Data.csproj", "net10.0", [new CorpusContext("AppDb", "sqlserver")])],
        };

        string page = CorpusReport.RenderSample(new Manifest(new Dictionary<string, string>(), [project]), _directory, new Verdicts(
        [
            same with { Edition = "enterprise" }, same with { Edition = "standard" },
            differs with { Edition = "enterprise" }, differs with { Edition = "standard", First = Reading.False, Second = Reading.False },
        ]), size: 30, seed: 1);

        Assert.Contains("3 of the 3 verdicts", page);
        Assert.Contains($"| MC0001 | sqlserver | enterprise, standard | `{Drop}` | True |", page);
        Assert.Contains($"| MC0001 | sqlserver | enterprise | `{DropNew}` | True |", page);
        Assert.Contains($"| MC0001 | sqlserver | standard | `{DropNew}` | False |", page);
    }

    [Fact]
    public void Verdicts_AreReadFromEveryFile()
    {
        string directory = Directory.CreateDirectory(Path.Combine(_directory, "verdicts")).FullName;
        File.WriteAllText(Path.Combine(directory, "one.json"),
            $$"""[{ "rule": "MC0001", "engine": "postgresql", "edition": null, "shape": "{{Drop}}", "first": "True", "second": "True", "reason": "r" }]""");
        File.WriteAllText(Path.Combine(directory, "two.json"),
            $$"""[{ "rule": "MC0001", "engine": "postgresql", "edition": null, "shape": "{{DropNew}}", "first": "False", "second": "False", "reason": "r" }]""");
        Save("owner/a", Drops("20260101000000_First", Drop, DropNew));

        string report = CorpusReport.Render(ManifestOf(["owner/a"]), _directory, Verdicts.Load(directory));

        Assert.Contains("| MC0001 | postgresql | - | Error | 1 | 2 | 1 | 1 | 0 | 50.0% |", report);
    }

    [Fact]
    public void AVerdictFileThatCannotBeRead_IsNamed()
    {
        string directory = Directory.CreateDirectory(Path.Combine(_directory, "verdicts")).FullName;
        File.WriteAllText(Path.Combine(directory, "one.json"), """[{ "rule": "MC0001", "first": "Yes" }]""");

        Assert.Contains("one.json", Assert.Throws<FormatException>(() => Verdicts.Load(directory)).Message);
        Assert.Contains("missing", Assert.Throws<FormatException>(() => Verdicts.Load(Path.Combine(_directory, "missing"))).Message);
    }

    [Fact]
    public void AVerdict_NeedsAReason_AKnownRule_AndToBeTheOnlyOne()
    {
        Assert.Throws<FormatException>(() => new Verdicts([True("MC0001", Drop) with { Reason = " " }]));
        Assert.Throws<FormatException>(() => new Verdicts([True("MC9999", Drop)]));
        Assert.Throws<FormatException>(() => new Verdicts([True("MC0001", Drop), False("MC0001", Drop)]));
    }

    [Fact]
    public void Editions_AreCountedApart()
    {
        CorpusProject project = ResultCheckTests.NewProject("owner/a");
        MigrationResult migration = Migration("20260101000000_First", "CreateIndexOperation");
        const string shape = "CreateIndexOperation; build=non-blocking; table=existing; transaction=alone";
        ContextResult context = Context("AppDb", "sqlserver", [migration],
            new RunResult("enterprise", false, []), new RunResult("enterprise", true, []),
            new RunResult("standard", false, [Finding("MC0003", Severity.Error, migration, 0, shape)]),
            new RunResult("standard", true, [Finding("MC0003", Severity.Error, migration, 0, shape)]));

        IReadOnlyList<CountedFinding> findings = CountedFinding.Of([(project, context)]);

        Assert.Equal("standard", Assert.Single(findings).Edition);
        var verdicts = new Verdicts([new Verdict("MC0003", "sqlserver", "standard", shape, Reading.True, Reading.True, "r")]);
        Assert.NotNull(verdicts.Find(findings[0]));
        Assert.Null(verdicts.Find(findings[0] with { Edition = "enterprise" }));
    }

    /// <summary>The snapshot of today can still show it, and every edition repeats that.</summary>
    [Fact]
    public void AColumnLeftBehind_IsCountedOnce_ForAllEditions()
    {
        MigrationResult migration = Migration("20260101000000_First", "AlterColumnOperation");
        MigrationResult other = Migration("20260102000000_Second", "AlterColumnOperation");
        Finding today = Finding("MC0019", Severity.Error, migration, 0, "AlterColumnOperation; column=other-1");
        Finding thatDay = Finding("MC0019", Severity.Error, other, 0, "AlterColumnOperation; column=other-2");
        ContextResult context = Context("AppDb", "sqlserver", [migration, other],
            [.. RunConfiguration.Of("sqlserver").Select(run => new RunResult(run.Edition, run.LargeTables, [today]))]) with
        {
            Release = new ReleaseResult(2, [], [new DeploymentResult(
                new string('b', 40), [migration.Id, other.Id], null, [], null, [], [today, thatDay], 0, 0)]),
        };

        IReadOnlyList<CountedFinding> findings = CountedFinding.Of([(ResultCheckTests.NewProject("owner/a"), context)]);

        Assert.Equal([(null, today), (null, thatDay)], findings.Select(f => (f.Edition, f.Finding)));
    }

    [Theory]
    [InlineData("20200517214107_AddPageInformation", "20200517213814_AddPageInformation", 1)]
    [InlineData("20230407145230_CustomFieldSql", "20230407145240_CustomFieldMySql", 1)]
    [InlineData("20230407145230_CustomField", "20230407145240_OtherField", 2)]
    public void TheSameChangeForSeveralDatabases_CountsOnce(string first, string second, int expected)
    {
        CorpusProject project = ResultCheckTests.NewProject("owner/a");
        CountedFinding[] findings =
        [
            new(project, "sqlserver", null, Finding("MC0001", Severity.Error, Migration(first, "DropColumnOperation"), 0, Drop)),
            new(project, "mysql", null, Finding("MC0001", Severity.Error, Migration(second, "DropColumnOperation"), 0, Drop)),
        ];

        Assert.Equal(expected, CountedFinding.IndependentOnAllDatabases(findings));
        CountedFinding ofAnotherProject = findings[0] with { Project = ResultCheckTests.NewProject("owner/b") };
        Assert.Equal(expected + 1, CountedFinding.IndependentOnAllDatabases([.. findings, ofAnotherProject]));
    }

    private string Render(string[] projects, params Verdict[] verdicts) =>
        CorpusReport.Render(ManifestOf(projects), _directory, new Verdicts(verdicts));

    private static Manifest ManifestOf(string[] projects) =>
        new(new Dictionary<string, string>(), [.. projects.Select(ResultCheckTests.NewProject)]);

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    private static Verdict True(string rule, string shape) => New(rule, shape, Reading.True, Reading.True);

    private static Verdict False(string rule, string shape) => New(rule, shape, Reading.False, Reading.False);

    private static Verdict New(string rule, string shape, Reading first, Reading second) =>
        new(rule, "postgresql", null, shape, first, second, "because");

    private static MigrationResult Migration(string id, params string[] operations) => new(id, null, operations, 0, 0);

    private static Finding Finding(string rule, Severity severity, MigrationResult migration, int operation, string shape) =>
        new(rule, severity, migration.Id, operation, shape, $"src/{migration.Id}.cs", 7);

    /// <summary>A migration with one dropped column for every shape.</summary>
    private static (MigrationResult Migration, Finding[] Findings) Drops(string id, params string[] shapes)
    {
        MigrationResult migration = Migration(id, [.. shapes.Select(_ => "DropColumnOperation")]);
        return (migration, [.. shapes.Select((shape, index) => Finding("MC0001", Severity.Error, migration, index, shape))]);
    }

    private static ContextResult Context(string name, string engine, IReadOnlyList<MigrationResult> migrations, params RunResult[] runs) =>
        new(name, engine, "10.0.0.0", null, [], ["20260109000000_Unreadable"], migrations, runs, ReleaseResult.None);

    private void Save(string project, params (MigrationResult Migration, Finding[] Findings)[] migrations)
    {
        Finding[] findings = [.. migrations.SelectMany(m => m.Findings)];
        Save(project, Context("AppDb", "postgresql", [.. migrations.Select(m => m.Migration)],
            new RunResult(null, false, findings), new RunResult(null, true, findings)));
    }

    private void Save(string project, ContextResult context)
    {
        string path = Directory.CreateDirectory(Path.Combine(_directory, project.Replace('/', '_'))).FullName;
        var run = new ProjectRun(project, new string('a', 40), "done", "exited 0", [], [], 1, 1);
        File.WriteAllText(Path.Combine(path, "run.json"), JsonSerializer.Serialize(run, CorpusJson.Options));
        File.WriteAllText(Path.Combine(path, "result.json"),
            JsonSerializer.Serialize(new ProjectResult(ProjectResult.CurrentVersion, [context]), CorpusJson.Options));
    }
}
