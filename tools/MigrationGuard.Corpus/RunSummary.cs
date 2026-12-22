using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using MigrationGuard.Core;

namespace MigrationGuard.Corpus;

/// <summary>How far corpus/run/project.sh got with a project.</summary>
/// <param name="Stage">The last stage: <c>source</c>, <c>restore</c>, <c>build</c>, <c>analyze</c>, <c>result</c>,
/// or <c>done</c>.</param>
/// <param name="Outcome">How the last stage ended, from the sandbox.</param>
/// <param name="ErrorCodes">Codes of the errors in the logs of all the stages, such as <c>CS0246</c>.</param>
/// <param name="RefusedHosts">Names the project asked for that are not on its list.</param>
internal sealed record ProjectRun(
    string Project,
    string Commit,
    string Stage,
    string Outcome,
    IReadOnlyList<string> ErrorCodes,
    IReadOnlyList<string> RefusedHosts,
    int Seconds,
    int DiskMegabytes);

/// <summary>
/// The Markdown summary of a run of the corpus. It says what could be analyzed; it is not the report about the
/// rules, which needs a verdict for every finding.
/// </summary>
internal static partial class RunSummary
{
    private const string Done = "done";
    private static readonly string[] Stages = ["source", "restore", "build", "analyze", "result", Done];

    /// <param name="resultsDirectory">One directory per project (<see cref="CorpusProject.DirectoryName"/>) with
    /// <c>run.json</c> and, when it was analyzed, <c>result.json</c>.</param>
    /// <param name="selected">The projects of the run. One without a directory is shown too: its machine can have
    /// stopped before it saved anything.</param>
    public static string Render(Manifest manifest, string resultsDirectory, IReadOnlyList<string> selected)
    {
        var contexts = new List<(CorpusProject Project, ContextResult Result)>();
        var page = new StringBuilder();
        page.Append("## Projects\n\n| Project | Last stage | Outcome | Error codes | Refused hosts | Time | Disk |\n|---|---|---|---|---|---|---|\n");
        foreach (CorpusProject project in selected.Select(manifest.Find))
        {
            (ProjectRun? run, IReadOnlyList<ContextResult> results) = Read(project, resultsDirectory);
            contexts.AddRange(results.Select(context => (project, context)));
            if (run is null)
            {
                Row(page, Code(project.Name), "-", "no result", "-", "-", "-", "-");
                continue;
            }

            Row(page, Code(project.Name), run.Stage, run.Outcome, Codes(run.ErrorCodes), Codes(run.RefusedHosts),
                TimeSpan.FromSeconds(run.Seconds).ToString(@"h\:mm\:ss", CultureInfo.InvariantCulture), $"{run.DiskMegabytes} MB");
        }

        page.Append("\n## Migrations\n\nRaw SQL by migrations and by operations; \"not analyzed\" is the part of the operations that MC0010 reports.\n\n");
        page.Append("| Project | DbContext | Database | EF Core | Migrations | Unreadable | Operations | Migrations with SQL | SQL operations | Not analyzed | Findings | With large tables |\n");
        page.Append("|---|---|---|---|---|---|---|---|---|---|---|---|\n");
        foreach ((CorpusProject project, ContextResult context) in contexts)
        {
            int operations = context.Migrations.Sum(migration => migration.Operations.Count);
            Row(page, Code(project.Name), Code(context.Context), context.Engine, context.EfCore ?? "?",
                Number(context.Migrations.Count), Number(context.Unreadable.Count), Number(operations),
                Share(context.Migrations.Count(migration => migration.Operations.Any(IsSql)), context.Migrations.Count),
                Share(context.Migrations.Sum(migration => migration.Operations.Count(IsSql)), operations),
                Share(context.Migrations.Sum(migration => migration.UnanalyzedSql), operations),
                Number(context.Findings.Count), Number(context.FindingsWithLargeTables.Count));
        }

        page.Append("\n## Problems of the released tool\n\n| Project | DbContext | Needs the ASP.NET Core runtime | Errors |\n|---|---|---|---|\n");
        foreach ((CorpusProject project, ContextResult context) in contexts.Where(c => c.Result.NeedsAspNetCore || c.Result.Errors.Count > 0))
            Row(page, Code(project.Name), Code(context.Context), context.NeedsAspNetCore ? "yes" : "no", Codes(context.Errors));

        page.Append("\n## Findings\n\nNot reviewed: these numbers say nothing about false positives.\n\n| Rule | Database | Severity | Projects | Findings | With large tables |\n|---|---|---|---|---|---|\n");
        var findings = contexts
            .SelectMany(c => c.Result.FindingsWithLargeTables.Select(finding => (c.Project, c.Result.Engine, finding, Large: true))
                .Concat(c.Result.Findings.Select(finding => (c.Project, c.Result.Engine, finding, Large: false))))
            .GroupBy(f => (f.finding.Rule, f.Engine, f.finding.Severity))
            .OrderBy(group => group.Key.Rule, StringComparer.Ordinal).ThenBy(group => group.Key.Engine, StringComparer.Ordinal).ThenByDescending(group => group.Key.Severity);
        foreach (var group in findings)
        {
            Row(page, group.Key.Rule, group.Key.Engine, group.Key.Severity.ToString(),
                Number(group.Select(f => f.Project).Distinct().Count()), Number(group.Count(f => !f.Large)), Number(group.Count(f => f.Large)));
        }

        return page.ToString();
    }

    /// <summary>False also when the tool found no migrations or a rule failed: such a project has no findings, but that
    /// says nothing about it.</summary>
    public static bool IsAnalyzed(Manifest manifest, string resultsDirectory, string name)
    {
        IReadOnlyList<ContextResult> contexts = Read(manifest.Find(name), resultsDirectory).Contexts;
        return contexts.Count > 0 && contexts.All(context =>
            context.Migrations.Count > 0
            && !context.Errors.Any(error => error.StartsWith(ContextAnalysis.AnalysisFailed, StringComparison.Ordinal)));
    }

    /// <summary>No run when the project has no directory, and no contexts when it did not get to the end.</summary>
    private static (ProjectRun? Run, IReadOnlyList<ContextResult> Contexts) Read(CorpusProject project, string resultsDirectory)
    {
        string directory = Path.Combine(resultsDirectory, project.DirectoryName);
        if (!Directory.Exists(directory))
            return (null, []);

        ProjectRun run = Read(Path.Combine(directory, "run.json"), project);
        if (run.Stage != Done)
            return (run, []);

        string result = Path.Combine(directory, "result.json");
        ResultCheck.Require(File.Exists(result), "a finished project without a result");
        return (run, ResultCheck.Read(ResultCheck.ReadFile(result), project).Contexts);
    }

    private static ProjectRun Read(string path, CorpusProject project)
    {
        ProjectRun run = ResultCheck.Parse<ProjectRun>(ResultCheck.ReadFile(path));
        ResultCheck.Require(run.Project == project.Name && run.Commit == project.Commit, "project of a run");
        ResultCheck.Require(Stages.Contains(run.Stage), "stage of a run");
        ResultCheck.Require(Outcome().IsMatch(run.Outcome), "outcome of a run");
        ResultCheck.Require(run.ErrorCodes.All(code => code is not null && ErrorCode().IsMatch(code)), "error code of a run");
        ResultCheck.Require(run.RefusedHosts.All(host => host is not null && HostName().IsMatch(host)), "host of a run");
        ResultCheck.Require(run is { Seconds: >= 0, DiskMegabytes: >= 0 }, "numbers of a run");
        return run;
    }

    private static bool IsSql(string kind) => kind == nameof(Microsoft.EntityFrameworkCore.Migrations.Operations.SqlOperation);

    private static void Row(StringBuilder page, params string[] cells) => page.Append("| ").AppendJoin(" | ", cells).Append(" |\n");

    /// <summary>As code, because GitHub turns even a bare host name into a link.</summary>
    private static string Code(string text) => $"`{text}`";

    private static string Codes(IReadOnlyList<string> texts) => texts.Count == 0 ? "-" : string.Join("<br>", texts.Select(Code));

    private static string Number(int number) => number.ToString(CultureInfo.InvariantCulture);

    private static string Share(int part, int all) =>
        all == 0 ? "-" : (100.0 * part / all).ToString("0.0", CultureInfo.InvariantCulture) + "%";

    [GeneratedRegex(@"\A(exited [0-9]{1,3}(, out of memory)?|time limit|sandbox failed)\z")]
    private static partial Regex Outcome();

    [GeneratedRegex(@"\A[A-Z]{2,10}[0-9]{2,5}\z")]
    private static partial Regex ErrorCode();

    [GeneratedRegex(@"\A[a-z0-9.-]{1,100}\z")]
    private static partial Regex HostName();
}
