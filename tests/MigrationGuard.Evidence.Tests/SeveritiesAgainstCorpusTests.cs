using System.Globalization;
using Microsoft.EntityFrameworkCore.Migrations;
using MigrationGuard.Core;
using MigrationGuard.Core.Release;
using MigrationGuard.LockLab;

namespace MigrationGuard.Evidence.Tests;

/// <summary>
/// The limits of ADR-006, checked against docs/evidence/corpus-report.md. Raising a severity by hand fails here until a
/// new run of the corpus supports it.
/// </summary>
public sealed class SeveritiesAgainstCorpusTests
{
    private const double MostNotTrueForAWarning = 10;

    /// <summary>
    /// Errors that rest on the lab, because the corpus has too few cases of them. They are older than the corpus or new
    /// on their engine. A severity is raised only with numbers, so a raised one does not belong here.
    /// </summary>
    private static readonly (string Rule, string Engine)[] ErrorsFromTheLab =
    [
        (RuleIds.MC0002, "mysql"),
        (RuleIds.MC0004, "postgresql"),
        (RuleIds.MC0005, "sqlserver"),
        (RuleIds.MC0012, "mysql"), (RuleIds.MC0012, "postgresql"), (RuleIds.MC0012, "sqlserver"),
        (RuleIds.MC0013, "mysql"), (RuleIds.MC0013, "postgresql"), (RuleIds.MC0013, "sqlserver"),
        (RuleIds.MC0014, "mysql"), (RuleIds.MC0014, "postgresql"), (RuleIds.MC0014, "sqlserver"),
        (RuleIds.MC0015, "postgresql"), (RuleIds.MC0015, "sqlserver"),
        // Not from the lock matrix: two versions of an application on one table (DeploymentTests).
        (RuleIds.MC0019, "mysql"), (RuleIds.MC0019, "postgresql"), (RuleIds.MC0019, "sqlserver"),
    ];

    /// <summary>They make no claim about a lock, so the lab does not measure them (ADR-006).</summary>
    private static readonly string[] RulesWithoutACase = [.. LockMatrix.RulesWithoutACase];

    /// <summary>Severities the rules give today, one for every rule, database and edition.</summary>
    private static readonly Dictionary<Pair, Severity> Live = HighestSeverities();

    private static readonly ReportRow[] Report = [.. ReadReport()];

    [Fact]
    public void Every_severity_is_supported_by_the_report_or_by_the_lab() => Assert.Empty(Unsupported(Live));

    [Fact]
    public void Every_rule_has_a_severity_to_check() =>
        Assert.Equal(
            MigrationAnalyzer.DefaultRules().Select(rule => rule.Id).Order(StringComparer.Ordinal),
            Live.Keys.Select(pair => pair.Rule).Distinct().Order(StringComparer.Ordinal));

    [Fact]
    public void Every_error_from_the_lab_is_still_one_and_has_no_large_sample() =>
        Assert.All(ErrorsFromTheLab, listed =>
        {
            Assert.Contains(Live, live => (live.Key.Rule, live.Key.Engine) == listed && live.Value == Severity.Error);
            Assert.DoesNotContain(Report, row =>
                (row.Pair.Rule, row.Pair.Engine) == listed && row.Severity == Severity.Error && row.IsEnough);
        });

    /// <summary>What happens when somebody raises a severity in a rule or a profile.</summary>
    [Fact]
    public void A_severity_raised_by_hand_is_not_supported()
    {
        Pair[] lower = [.. Live.Where(live => live.Value != Severity.Error).Select(live => live.Key)];

        Assert.NotEmpty(lower);
        Assert.All(lower, pair => Assert.Equal(
            [$"{pair}: Error"],
            Unsupported(new Dictionary<Pair, Severity>(Live) { [pair] = Severity.Error })));
        Assert.All(lower.Where(pair => Live[pair] == Severity.Info && Report.Any(row => row.Pair == pair)), pair => Assert.Equal(
            [$"{pair}: Warning"],
            Unsupported(new Dictionary<Pair, Severity>(Live) { [pair] = Severity.Warning })));
    }

    /// <summary>A new run changes the report, and nobody would notice the old numbers.</summary>
    [Fact]
    public void The_readme_shows_the_numbers_of_the_report()
    {
        string root = Path.Combine(EvidenceFiles.DataDirectory, "..", "..", "..");
        string text = File.ReadAllText(Path.Combine(root, "README.md"));
        string[] report = File.ReadAllLines(Path.Combine(root, "docs", "evidence", "corpus-report.md"));
        string projects = report[2].Split(" on the migrations of ")[1].Split(". ")[0];
        string[] all = report.Single(line => line.StartsWith("| All |", StringComparison.Ordinal)).Trim('|', ' ').Split('|', StringSplitOptions.TrimEntries);

        Assert.Contains($"{Number(int.Parse(all[3], CultureInfo.InvariantCulture))} migrations of {projects}.", text);
        Assert.Contains($"{double.Parse(all[4].TrimEnd('%'), CultureInfo.InvariantCulture):0}% of the migrations contain raw SQL", text);
        Assert.All(
            Report.Where(row => row.Pair.Edition is null or "enterprise").GroupBy(row => row.Severity),
            rows => Assert.Contains(
                $"| {rows.Key} | {Number(rows.Sum(r => r.Findings))} | {Number(rows.Sum(r => r.False))} | {Number(rows.Sum(r => r.Uncertain))} |", text));

        static string Number(int value) => value.ToString("N0", CultureInfo.InvariantCulture);
    }

    private static string[] Unsupported(Dictionary<Pair, Severity> severities) =>
        [.. severities.Where(live => !IsSupported(live.Key, live.Value)).Select(live => $"{live.Key}: {live.Value}")];

    private static bool IsSupported(Pair pair, Severity severity)
    {
        ReportRow[] rows = [.. Report.Where(row => row.Pair == pair)];
        ReportRow[] same = [.. rows.Where(row => row.Severity == severity)];
        return severity switch
        {
            Severity.Error => ErrorsFromTheLab.Contains((pair.Rule, pair.Engine))
                || (same is [var row] && row.IsEnough && row.NotTrue == 0),
            // With a small sample the lab decides, and a rule new on the engine is not in the report at all.
            Severity.Warning => rows.Length == 0
                || (rows.Any(row => row.Severity >= Severity.Warning)
                    && same.All(row => !row.IsEnough || row.NotTrue < MostNotTrueForAWarning)),
            _ => true,
        };
    }

    private static Dictionary<Pair, Severity> HighestSeverities()
    {
        var found =
            from evidence in EvidenceFiles.ReadAll()
            from diagnostic in FindingsOf(evidence)
            select (Pair: new Pair(diagnostic.RuleId, evidence.Engine, evidence.Edition), diagnostic.Severity);
        return found.GroupBy(f => f.Pair).ToDictionary(group => group.Key, group => group.Max(f => f.Severity));
    }

    private static IEnumerable<Diagnostic> FindingsOf(LockLab.Evidence evidence)
    {
        IEnumerable<Diagnostic> measured = LabEngine.Find(evidence.Engine).CasesFor(evidence.Server)
            .Where(c => c.Role == CaseRole.Operation)
            .SelectMany(c => Verdicts.Analyze(c, evidence));
        ProviderProfile profile = Verdicts.ProfileOf(evidence);
        MigrationInfo notMeasured = NotMeasured(profile, evidence);
        var leftBehind = new ColumnsLeftBehind([new ColumnLeftBehind(notMeasured.Id, "orders", "note", notMeasured.UpOperations[0])], []);
        return measured.Concat(MigrationAnalyzer.CreateDefault()
            .Analyze([notMeasured], new AnalysisContext(profile, ["orders"]).With(release: null, leftBehind))
            .Diagnostics.Where(d => RulesWithoutACase.Contains(d.RuleId)));
    }

    private static MigrationInfo NotMeasured(ProviderProfile profile, LockLab.Evidence evidence)
    {
        var up = new MigrationBuilder(profile.ActiveProvider);
        up.AddColumn<string>("summary", "orders", nullable: true);
        up.AddColumn<string>("payload", "orders", "json", nullable: true);
        up.Sql("UPDATE orders SET summary = note");
        up.CreateIndex("ix_orders_wide", "orders", ["a", "b", "c", "d"]);
        var down = new MigrationBuilder(profile.ActiveProvider);
        down.DropColumn("summary", "orders");
        return new MigrationInfo(
            "20260101000000_NotMeasured", up.Operations, down.Operations,
            providerPackageVersion: Version.Parse(evidence.ProviderVersion), efCoreVersion: Version.Parse(evidence.EfCore));
    }

    private static IEnumerable<ReportRow> ReadReport()
    {
        string[] lines = File.ReadAllLines(Path.Combine(EvidenceFiles.DataDirectory, "..", "corpus-report.md"));
        string[][] rows =
        [
            .. lines.SkipWhile(line => line != "## Rules").Skip(1)
                .TakeWhile(line => !line.StartsWith("## ", StringComparison.Ordinal))
                .Where(line => line.StartsWith("| ", StringComparison.Ordinal))
                .Select(line => line.Trim('|', ' ').Split(" | ")),
        ];
        Assert.Equal(
            ["Rule", "Database", "Edition", "Severity", "Projects", "Findings", "True", "False", "Uncertain", "Not true", "Independent", "Not true", "Median", "Sample"],
            rows[0]);
        return rows.Skip(1).Select(cells => new ReportRow(
            new Pair(cells[0], cells[1], cells[2] == "-" ? null : cells[2]),
            Enum.Parse<Severity>(cells[3]),
            Number(cells[5]),
            Number(cells[7]),
            Number(cells[8]),
            // By findings and by independent findings, whichever is worse.
            Math.Max(Percent(cells[9]), Percent(cells[11])),
            cells[13] == "enough"));

        static int Number(string cell) => int.Parse(cell, CultureInfo.InvariantCulture);

        static double Percent(string cell) => double.Parse(cell.TrimEnd('%'), CultureInfo.InvariantCulture);
    }

    private sealed record Pair(string Rule, string Engine, string? Edition)
    {
        public override string ToString() => string.Join(' ', new[] { Rule, Engine, Edition }.OfType<string>());
    }

    private sealed record ReportRow(
        Pair Pair, Severity Severity, int Findings, int False, int Uncertain, double NotTrue, bool IsEnough);
}
