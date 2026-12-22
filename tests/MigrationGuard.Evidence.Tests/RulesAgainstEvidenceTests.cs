using MigrationGuard.Core;
using MigrationGuard.LockLab;

namespace MigrationGuard.Evidence.Tests;

/// <summary>Compares the rules with the recorded measurements. Needs no database.</summary>
public sealed class RulesAgainstEvidenceTests
{
    /// <summary>The rules about locks. The rest is listed in the matrix with the reason why it has no row.</summary>
    private static readonly string[] LockRules =
    [
        RuleIds.MC0003, RuleIds.MC0004, RuleIds.MC0005, RuleIds.MC0006, RuleIds.MC0011,
        RuleIds.MC0012, RuleIds.MC0013, RuleIds.MC0014, RuleIds.MC0015, RuleIds.MC0018,
    ];

    /// <summary>Rules that never report anything on MySQL.</summary>
    private static readonly string[] SilentOnMySql =
        [RuleIds.MC0003, RuleIds.MC0011, RuleIds.MC0015, RuleIds.MC0018];

    /// <summary>The same on SQL Server.</summary>
    private static readonly string[] SilentOnSqlServer = [RuleIds.MC0018];

    private static readonly IReadOnlyList<LockLab.Evidence> All = EvidenceFiles.ReadAll();

    /// <summary>File names of the measurements with every case.</summary>
    public static TheoryData<string> References =>
        new(LabEngine.All.SelectMany(engine => engine.Servers.Select(server =>
            LockLab.Evidence.FileNameOf(engine.Name, server, build: null))));

    public static TheoryData<string> Files => new(All.Select(e => e.FileName));

    [Theory]
    [MemberData(nameof(References))]
    public void Rules_disagree_with_the_measurement_only_where_we_know_it(string file)
    {
        LockLab.Evidence evidence = Find(file);
        var measured = evidence.Cases.Select(c => c.Id).ToHashSet();

        Assert.Equal(
            KnownDiscrepancies.All.Keys
                .Where(d => d.Engine == evidence.Engine && d.Edition == evidence.Edition && measured.Contains(d.CaseId))
                .OrderBy(d => d.CaseId, StringComparer.Ordinal),
            Discrepancy.In(evidence).OrderBy(d => d.CaseId, StringComparer.Ordinal));
    }

    [Theory]
    [MemberData(nameof(Files))]
    public void Another_ef_core_or_provider_adds_no_unknown_disagreement(string file) =>
        Assert.Empty(Discrepancy.In(Find(file)).Except(KnownDiscrepancies.All.Keys));

    [Fact]
    public void Every_known_disagreement_is_about_a_defined_case() =>
        Assert.All(KnownDiscrepancies.All.Keys, d => Assert.Contains(
            LabEngine.Find(d.Engine).Servers.Where(server => server.Edition == d.Edition).SelectMany(LabEngine.Find(d.Engine).CasesFor),
            c => c.Id == d.CaseId));

    [Theory]
    [MemberData(nameof(References))]
    public void Every_case_is_measured_and_every_measurement_has_a_case(string file)
    {
        LockLab.Evidence evidence = Find(file);
        IEnumerable<(string, string?)> defined = LabEngine.Find(evidence.Engine).MeasuredCasesFor(evidence.Server)
            .SelectMany(c => c.Variants.Count == 0 ? [(c.Id, null)] : c.Variants.Select(v => (c.Id, (string?)v.Name)));

        Assert.Equal(defined, evidence.Cases.Select(result => (result.Id, result.Variant)));
        Assert.All(
            LabEngine.Find(evidence.Engine).CasesFor(evidence.Server),
            c => Assert.NotEqual(Outcome.NotMeasured, Verdicts.Of(c, evidence).Outcome));
    }

    [Fact]
    public void Every_file_is_an_engine_version_the_lab_measures() =>
        Assert.All(All, evidence =>
        {
            Assert.Contains(evidence.Server, LabEngine.Find(evidence.Engine).Servers);
            Assert.True(File.Exists(Path.Combine(EvidenceFiles.DataDirectory, evidence.FileName)), evidence.FileName);
        });

    /// <summary>For every EF Core and provider of this build: the reference has the SQL of every case, another one a
    /// measurement of its own for exactly the cases with other SQL.</summary>
    [Theory]
    [MemberData(nameof(References))]
    public void The_measured_sql_is_the_sql_ef_core_generates(string file)
    {
        LockLab.Evidence reference = Find(file);
        foreach (LabEngine engine in LabEngine.WithEveryProviderOf(reference.Engine))
        {
            LabCase[] cases = [.. engine.MeasuredCasesFor(reference.Server)];
            string? build = LabRun.BuildFor(engine, reference.Server);
            LockLab.Evidence? own = All.SingleOrDefault(
                e => e.FileName == LockLab.Evidence.FileNameOf(engine.Name, reference.Server, build));

            string[] different = [.. cases.Where(c => !LabRun.HasSameSql(reference, engine, c)).Select(c => c.Id)];
            Assert.Equal(build is null ? [] : own?.Cases.Select(c => c.Id).Distinct() ?? [], different);
            if (own is not null)
                Assert.All(cases.Where(c => own.Cases.Any(r => r.Id == c.Id)), c => Assert.True(LabRun.HasSameSql(own, engine, c), c.Id));
        }
    }

    [Theory]
    [MemberData(nameof(References))]
    public void Every_advice_a_rule_prints_has_a_case_that_quotes_it(string file)
    {
        LockLab.Evidence evidence = Find(file);
        LabCase[] cases = [.. LabEngine.Find(evidence.Engine).CasesFor(evidence.Server)];
        ILookup<string, string> printed = cases
            .Where(c => c.Role == CaseRole.Operation)
            .SelectMany(c => Verdicts.Analyze(c, evidence))
            .ToLookup(d => d.RuleId, d => d.SafeAlternative ?? "");
        ILookup<string, LabCase> advices = cases.Where(c => c.Role == CaseRole.Advice).ToLookup(c => c.RuleId);

        Assert.All(printed, rule => Assert.True(advices.Contains(rule.Key), $"{rule.Key} has no advice case"));
        Assert.All(advices.SelectMany(rule => rule), advice =>
            Assert.Contains(printed[advice.RuleId], text =>
                text.Contains(advice.AdviceQuote!, StringComparison.OrdinalIgnoreCase)
                && (advice.AnnouncedError is null || text.Contains($"error {advice.AnnouncedError}", StringComparison.Ordinal))));
    }

    /// <summary>Microsoft does not document these costs, so the rule may claim only what was measured.</summary>
    [Fact]
    public void Type_changes_on_sql_server_are_rated_by_their_measured_class()
    {
        ProviderProfile profile = DbProvider.SqlServer(2022);

        Assert.All(SqlServerCases.HeavyTypeChanges, c => Assert.Equal(RewriteRisk.Certain, profile.ColumnTypeChangeRewrites(c.From, c.To)));
        Assert.All(SqlServerCases.LightTypeChanges, c => Assert.Equal(RewriteRisk.None, profile.ColumnTypeChangeRewrites(c.From, c.To)));
        AssertMeasured(SqlServerTypeChange.MeasuredAsHeavy, SqlServerCases.HeavyTypeChanges);
        AssertMeasured(SqlServerTypeChange.MeasuredAsLight, SqlServerCases.LightTypeChanges);

        static void AssertMeasured((string From, string To)[] claimed, (string From, string To)[] measured)
        {
            var classes = measured.Select(c => SqlServerTypeChange.Of(c.From, c.To)).ToHashSet();
            Assert.All(claimed, c => Assert.Contains(SqlServerTypeChange.Of(c.From, c.To), classes));
            Assert.Distinct(claimed.Select(c => SqlServerTypeChange.Of(c.From, c.To)));
        }
    }

    [Theory]
    [MemberData(nameof(References))]
    public void Every_lock_rule_has_a_case_it_reports_and_one_it_does_not(string file)
    {
        // MC0018 is silent only with the provider for EF Core 11, so its file counts, too.
        LockLab.Evidence evidence = Find(file);
        ILookup<bool, string> rulesByReported = All
            .Where(e => e.Engine == evidence.Engine && e.Server == evidence.Server)
            .SelectMany(e => LabEngine.Find(e.Engine).CasesFor(e.Server)
                .Where(c => c.Role == CaseRole.Operation && LockRules.Contains(c.RuleId))
                .Select(c => (c.RuleId, Reported: Verdicts.Analyze(c, e).Count > 0)))
            .ToLookup(c => c.Reported, c => c.RuleId);
        string[] neverReported =
            evidence.Engine == LabEngine.MySql.Name ? SilentOnMySql
            : evidence.Engine == LabEngine.SqlServer.Name ? SilentOnSqlServer
            : [];

        Assert.Equal(LockRules.Except(neverReported), rulesByReported[true].Distinct().Order(StringComparer.Ordinal));
        Assert.Equal(LockRules, rulesByReported[false].Distinct().Order(StringComparer.Ordinal));
    }

    [Fact]
    public void The_page_shows_what_the_files_say() =>
        Assert.Equal(LockMatrix.Render(All, EvidenceFiles.ReadAllTransactions()), File.ReadAllText(EvidenceFiles.MatrixPage));

    private static LockLab.Evidence Find(string file) => EvidenceFiles.Read(Path.Combine(EvidenceFiles.DataDirectory, file));
}
