using System.Text.Json;
using MigrationGuard.Core;
using MigrationGuard.ReleaseFixtures;
using MigrationGuard.Tool.Tests;

namespace MigrationGuard.Testing.Tests;

/// <summary>
/// <c>o.ReleaseRef</c> and <c>o.Report</c> (ADR-007). The comparison itself is tested with the CLI. This file is compiled
/// for EF Core 8 and 11: here the migrations are read in the process of the test.
/// </summary>
public sealed class ReleaseRefTests : IDisposable
{
    private static readonly string Version = typeof(ShopContext).Assembly.GetName().Name!.Split('.')[^1];

    private readonly TempGitRepository _repository = new();
    private readonly List<string> _reports = [];

    public void Dispose() => _repository.Dispose();

    [Fact]
    public void ReleaseStoppedUsingTheColumn_Passes()
    {
        Release("StopUsingBio");

        Check();

        string report = Assert.Single(_reports);
        Assert.Contains("MigrationGuard: no issues found.", report);
        Assert.Contains($"Checked against release HEAD ({_repository.HeadSha()[..7]}):", report);
        Assert.Contains("Drops column \"Bio\" from \"Customers\".", report);
    }

    [Fact]
    public void ReleaseUsesTheColumn_Throws()
    {
        Release("InitialCreate");

        MigrationGuardException thrown = Assert.Throws<MigrationGuardException>(() => Check());

        Assert.Equal(ReleaseVerdict.StillMapped, Assert.Single(thrown.Diagnostics).Release);
        Assert.Contains("still maps it.", thrown.Message);
        Assert.Equal(thrown.Message, Assert.Single(_reports));
    }

    [Fact]
    public void Doubt_ThrowsAlthoughItIsAWarning()
    {
        ReleaseThatMentionsBio();

        MigrationGuardException thrown = Assert.Throws<MigrationGuardException>(() => Check());

        Assert.Equal(Severity.Warning, Assert.Single(thrown.Diagnostics).Severity);
        Assert.Contains("still mentions it: src/Report.cs:1.", thrown.Message);
        Assert.Contains("o.Severity(\"MC0001\", Severity.Warning)", thrown.Message);
        Assert.Equal(thrown.Message, Assert.Single(_reports));
    }

    [Theory]
    [InlineData(Severity.Warning)]
    [InlineData(Severity.Info)]
    [InlineData(Severity.None)]
    public void Doubt_OfARuleLoweredByTheUser_Passes(Severity severity)
    {
        ReleaseThatMentionsBio();
        Check(o => o.Severity(RuleIds.MC0001, severity));
        Assert.Single(_reports);
    }

    [Fact]
    public void Doubt_OfARuleSetToError_Throws()
    {
        ReleaseThatMentionsBio();
        Assert.Throws<MigrationGuardException>(() => Check(o => o.Severity(RuleIds.MC0001, Severity.Error)));
    }

    [Fact]
    public void MigrationInTheBaseline_IsReadAsHistory()
    {
        // Neither the release nor its models have Phone. That a skipped migration adds it is what tells it from a column
        // that no model ever had.
        ReleaseFixture.Release(_repository, Version, "Parallel", last: "InitialCreate");

        MigrationCheck.Assert<ParallelContext>(Configure(o => o.ReleaseRef = "HEAD", "Parallel", judged: "DropPhone"), _repository.Root);

        Assert.Contains($"does not know it: {ReleaseFixture.Id(Version, "Parallel", "AddPhone")} adds it later", Assert.Single(_reports));
    }

    [Fact]
    public void WithoutARelease_ReportsEveryRunAndNothingElseChanges()
    {
        AnalysisResult result = MigrationCheck.Analyze<ShopContext>(Configure());

        Assert.Null(result.Release);
        Assert.Null(Assert.Single(result.Diagnostics).Release);
        Assert.Equal(DiagnosticFormatter.FormatReport(result), Assert.Single(_reports));
    }

    [Fact]
    public void OutputDirectoryOfTheTest_IsInTheRepository()
    {
        // The public entry point takes the repository around the test assembly, which is this one.
        AnalysisResult result = MigrationCheck.Analyze<ShopContext>(o => o.ReleaseRef = "HEAD");
        Assert.Equal("HEAD", result.Release?.Ref);
    }

    [Fact]
    public void RefThatIsNotInTheRepository_SaysHowToFetchIt()
    {
        Release("StopUsingBio");

        var thrown = Assert.Throws<InvalidOperationException>(() => Check(o => o.ReleaseRef = "v4.2"));

        Assert.Contains("'v4.2' could not be resolved", thrown.Message);
        Assert.Contains("fetch-depth: 0", thrown.Message);
    }

    [Fact]
    public void NoRepository_IsAnError()
    {
        string directory = Directory.CreateTempSubdirectory("mg-").FullName;
        try
        {
            var thrown = Assert.Throws<InvalidOperationException>(
                () => MigrationCheck.Assert<ShopContext>(Configure(o => o.ReleaseRef = "HEAD"), directory));
            Assert.Contains("not a git repository", thrown.Message);
            Assert.Contains(directory, thrown.Message);
        }
        finally
        {
            Directory.Delete(directory);
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    public void EmptyRef_IsAnError(string releaseRef)
    {
        var thrown = Assert.Throws<ArgumentException>(() => Check(o => o.ReleaseRef = releaseRef));
        Assert.Contains("o.ReleaseRef requires a non-empty git ref", thrown.Message);
    }

    [Fact]
    public void WriteBaseline_WithARelease_IsAnError()
    {
        string path = Path.Combine(_repository.Root, "baseline.json");

        var thrown = Assert.Throws<ArgumentException>(
            () => MigrationCheck.WriteBaseline<ShopContext>(path, o => o.ReleaseRef = "HEAD"));

        Assert.Contains("o.ReleaseRef cannot be combined with WriteBaseline", thrown.Message);
        Assert.False(File.Exists(path));
    }

    private void Release(string last, Action? arrange = null) =>
        ReleaseFixture.Release(_repository, Version, "Shop", last, arrange: arrange);

    private void ReleaseThatMentionsBio() => Release("StopUsingBio", () => _repository.Write(
        "src/Report.cs", "const string Sql = \"select id, bio from customers\";"));

    /// <summary>Asserts DropBio against HEAD; the other migrations are in the baseline.</summary>
    private void Check(Action<MigrationGuardOptions>? configure = null) => MigrationCheck.Assert<ShopContext>(
        Configure(o =>
        {
            o.ReleaseRef = "HEAD";
            configure?.Invoke(o);
        }),
        Path.Combine(_repository.Root, "src"));

    private Action<MigrationGuardOptions> Configure(
        Action<MigrationGuardOptions>? configure = null, string context = "Shop", string judged = "DropBio") => o =>
    {
        o.Provider = DbProvider.PostgreSql(16);
        string judgedId = ReleaseFixture.Id(Version, context, judged);
        o.Baseline = _repository.Write(
            ".git/baseline.json", JsonSerializer.Serialize(ReleaseFixture.Ids(Version, context).Where(id => id != judgedId)));
        o.Report = _reports.Add;
        configure?.Invoke(o);
    };
}
