using MigrationGuard.Core;
using MigrationGuard.LockLab;
using static MigrationGuard.LockLab.LabCase;

namespace MigrationGuard.Evidence.Tests;

/// <summary>The comparison itself, on made-up observations.</summary>
public sealed class VerdictsTests
{
    private static readonly StepResult Nothing = Step();
    private static readonly StepResult Rewrite = Step(blocks: true, grows: true, rewrites: true);
    private static readonly StepResult Scan = Step(blocks: true, grows: true);
    private static readonly StepResult ShortLock = Step(blocks: true);
    private static readonly StepResult OnlineRebuild = Step(grows: true, rewrites: true);
    private static readonly StepResult OnlineBuild = Step(grows: true);
    private static readonly StepResult Rejected = new() { Sql = [], Error = "1075: no" };

    [Theory]
    [InlineData(Severity.Error, Outcome.Confirmed)]
    [InlineData(null, Outcome.MissedRisk)]
    public void Blocking_work_that_grows_is_what_the_lock_rules_warn_about(Severity? reported, Outcome expected) =>
        Assert.Equal(new Verdict(expected, reported), Judge("mc0004-x", reported, Scan));

    [Theory]
    [InlineData(Severity.Warning, Outcome.FalseAlarm)]
    [InlineData(null, Outcome.CorrectSilence)]
    public void A_short_lock_is_not_what_most_lock_rules_warn_about(Severity? reported, Outcome expected) =>
        Assert.Equal(new Verdict(expected, reported), Judge("mc0011-x", reported, ShortLock));

    [Fact]
    public void Growing_work_that_blocks_nobody_is_not_a_risk() =>
        Assert.Equal(Outcome.CorrectSilence, Judge("mc0003-x", null, OnlineBuild).Outcome);

    [Fact]
    public void A_rebuild_that_blocks_nobody_confirms_a_warning_but_not_an_error()
    {
        Assert.Equal(new Verdict(Outcome.Confirmed, Severity.Warning), Judge("mc0004-x", Severity.Warning, OnlineRebuild));
        Assert.Equal(new Verdict(Outcome.Confirmed, Severity.Error, SeverityTooHigh: true), Judge("mc0004-x", Severity.Error, OnlineRebuild));
    }

    [Fact]
    public void Dropping_an_index_is_a_risk_when_it_blocks_but_an_error_only_when_the_time_grows()
    {
        Assert.Equal(new Verdict(Outcome.Confirmed, Severity.Error, SeverityTooHigh: true), Judge("mc0018-x", Severity.Error, ShortLock));
        Assert.Equal(new Verdict(Outcome.Confirmed, Severity.Warning), Judge("mc0018-x", Severity.Warning, ShortLock));
        Assert.Equal(Outcome.CorrectSilence, Judge("mc0018-x", null, Nothing).Outcome);
    }

    [Fact]
    public void A_foreign_key_is_a_risk_when_writes_are_blocked_even_for_a_short_time()
    {
        Assert.Equal(Outcome.MissedRisk, Judge("mc0006-x", null, ShortLock).Outcome);
        Assert.Equal(Outcome.FalseAlarm, Judge("mc0006-x", Severity.Warning, Nothing).Outcome);
    }

    [Fact]
    public void A_foreign_key_without_a_lighter_way_is_a_risk_only_when_the_time_grows()
    {
        LabCase labCase = Operation("mc0006-x", "x", _ => { }) with { HasNoLighterWay = true };

        Assert.Equal(Outcome.CorrectSilence, Verdicts.Of(labCase, [new(labCase.Id, null, [ShortLock])], null).Outcome);
        Assert.Equal(Outcome.MissedRisk, Verdicts.Of(labCase, [new(labCase.Id, null, [Scan])], null).Outcome);
    }

    [Fact]
    public void Dropping_and_renaming_are_judged_by_the_running_version_not_by_the_lock()
    {
        Assert.Equal(new Verdict(Outcome.Confirmed, Severity.Error), Judge("mc0001-x", Severity.Error, Step(breaks: true)));
        Assert.Equal(new Verdict(Outcome.FalseAlarm, Severity.Error), Judge("mc0002-x", Severity.Error, Step(blocks: true, breaks: false)));
        Assert.Equal(new Verdict(Outcome.NotMeasured, Severity.Error), Judge("mc0002-x", Severity.Error, ShortLock));
    }

    [Fact]
    public void One_harmful_variant_confirms_a_warning_and_an_error_needs_all_of_them()
    {
        LabCase labCase = Operation("mc0005-x", "x", _ => { });
        CaseResult[] results = [new(labCase.Id, "UTC", [ShortLock]), new(labCase.Id, "Warsaw", [Rewrite])];

        Assert.Equal(new Verdict(Outcome.Confirmed, Severity.Warning), Verdicts.Of(labCase, results, Severity.Warning));
        Assert.Equal(new Verdict(Outcome.Confirmed, Severity.Error, SeverityTooHigh: true), Verdicts.Of(labCase, results, Severity.Error));
        Assert.Equal(new Verdict(Outcome.MissedRisk), Verdicts.Of(labCase, results, null));
    }

    [Fact]
    public void Every_step_of_an_operation_counts() =>
        Assert.Equal(Outcome.Confirmed, Judge("mc0015-x", Severity.Error, Nothing, Scan).Outcome);

    [Fact]
    public void An_operation_the_engine_rejects_is_not_compared()
    {
        Assert.Equal(new Verdict(Outcome.DoesNotRun, Severity.Error), Judge("mc0014-x", Severity.Error, Nothing, Rejected));
        Assert.Equal(new Verdict(Outcome.DoesNotRun), Judge("mc0011-x", null, Rejected));
    }

    [Fact]
    public void An_operation_the_edition_does_not_have_is_a_risk_the_rule_has_to_name()
    {
        LabCase labCase = Operation("mc0003-x", "x", _ => { });
        CaseResult[] results = [new(labCase.Id, null, [new StepResult { Sql = [], Error = "1712: no" }])];

        Assert.Equal(new Verdict(Outcome.MissedRisk), Verdicts.Of(labCase, results, null));
        Assert.Equal(new Verdict(Outcome.MissedRisk, Severity.Warning), Verdicts.Of(labCase, results, Severity.Warning, "holds the lock"));
        Assert.Equal(new Verdict(Outcome.Confirmed, Severity.Error), Verdicts.Of(labCase, results, Severity.Error, "fails with error 1712"));
    }

    [Fact]
    public void A_short_lock_the_engine_cannot_avoid_is_no_reason_to_report_a_dropped_index()
    {
        LabCase labCase = Operation("mc0018-x", "x", _ => { }) with { HasNoLighterWay = true };

        Assert.Equal(new Verdict(Outcome.CorrectSilence), Verdicts.Of(labCase, [new(labCase.Id, null, [ShortLock])], null));
        Assert.Equal(new Verdict(Outcome.MissedRisk), Verdicts.Of(labCase, [new(labCase.Id, null, [Scan])], null));
    }

    [Fact]
    public void A_case_without_a_result_is_not_measured()
    {
        Assert.Equal(new Verdict(Outcome.NotMeasured, Severity.Error), Judge("mc0004-x", Severity.Error));
        Assert.Equal(
            new Verdict(Outcome.NotMeasured, Severity.Error),
            Judge("mc0004-x", Severity.Error, new StepResult { Sql = [] }));
    }

    [Fact]
    public void An_advice_works_when_no_step_blocks_for_a_time_that_grows()
    {
        LabCase advice = Avoids("mc0004-x", "x", "x", _ => { });
        Assert.Equal(Outcome.AdviceWorks, Judge(advice, ShortLock, OnlineBuild).Outcome);
        Assert.Equal(Outcome.AdviceFails, Judge(advice, ShortLock, Scan).Outcome);
        Assert.Equal(Outcome.AdviceFails, Judge(advice, ShortLock, Rejected).Outcome);
        Assert.Equal(Outcome.NotMeasured, Judge(advice).Outcome);
    }

    [Fact]
    public void An_advice_against_a_short_lock_must_not_take_one()
    {
        LabCase advice = Avoids("mc0018-x", "x", "x", _ => { });
        Assert.Equal(Outcome.AdviceFails, Judge(advice, ShortLock).Outcome);
        Assert.Equal(Outcome.AdviceWorks, Judge(advice, OnlineBuild).Outcome);
    }

    [Fact]
    public void An_advice_may_fail_only_with_the_error_the_rule_names()
    {
        LabCase advice = Avoids("mc0003-x", "x", "x", _ => { }) with { AnnouncedError = "1712" };
        Assert.Equal(Outcome.AdviceNamesError, Judge(advice, new StepResult { Sql = [], Error = "1712: no" }).Outcome);
        Assert.Equal(Outcome.AdviceFails, Judge(advice, Rejected).Outcome);
        Assert.Equal(Outcome.AdviceFails, Judge(advice, Scan).Outcome);
        Assert.Equal(Outcome.AdviceWorks, Judge(advice, OnlineBuild).Outcome);
    }

    [Fact]
    public void An_advice_that_moves_the_cost_starts_light_and_pays_later()
    {
        LabCase advice = MovesCost("mc0014-x", "x", "x", _ => { });
        Assert.Equal(Outcome.AdviceWorks, Judge(advice, ShortLock, Rewrite).Outcome);
        Assert.Equal(Outcome.AdviceFails, Judge(advice, Rewrite, ShortLock).Outcome);
        Assert.Equal(Outcome.AdviceFails, Judge(advice, ShortLock, Nothing).Outcome);
    }

    [Fact]
    public void Some_cases_are_not_compared()
    {
        Assert.Equal(Outcome.Organizational, Judge(Organizational("mc0001-x", "x", "x")).Outcome);
        Assert.Equal(Outcome.Reference, Judge(Reference("mc0004-x", "x", _ => { }), Scan).Outcome);
    }

    private static Verdict Judge(string id, Severity? reported, params StepResult[] steps)
    {
        LabCase labCase = Operation(id, "x", _ => { });
        return Verdicts.Of(labCase, steps.Length == 0 ? [] : [new CaseResult(id, null, steps)], reported);
    }

    private static Verdict Judge(LabCase labCase, params StepResult[] steps) =>
        Verdicts.Of(labCase, steps.Length == 0 ? [] : [new CaseResult(labCase.Id, null, steps)], null);

    private static StepResult Step(bool blocks = false, bool grows = false, bool rewrites = false, bool? breaks = null) => new()
    {
        Sql = [],
        Locks = [new TableLock("orders", "x", BlocksReads: blocks, BlocksWrites: blocks)],
        ReadsEveryRow = grows,
        RewritesTable = rewrites,
        WorkGrowsWithTable = grows,
        BreaksPreviousVersion = breaks,
    };
}
