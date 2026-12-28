using MigrationGuard.Core;

namespace MigrationGuard.LockLab;

/// <summary>What the measurement says about a rule or an advice.</summary>
public enum Outcome
{
    /// <summary>The rule reports the operation, and what it warns about was measured.</summary>
    Confirmed,

    /// <summary>The rule reports the operation, but what it warns about did not happen.</summary>
    FalseAlarm,

    /// <summary>What the rule warns about was measured, but it is silent, or it does not name error 1712.</summary>
    MissedRisk,

    /// <summary>The rule is silent, and there was nothing to report.</summary>
    CorrectSilence,

    /// <summary>The engine rejects the operation, and no rule claims anything about that.</summary>
    DoesNotRun,

    /// <summary>The advice keeps its promise.</summary>
    AdviceWorks,

    /// <summary>The advice fails, or its steps cost what the rule warns about.</summary>
    AdviceFails,

    /// <summary>The engine rejects the advice with the error the rule names, so nobody is surprised.</summary>
    AdviceNamesError,

    /// <summary>The advice is a way of working; there is nothing to measure.</summary>
    Organizational,

    /// <summary>A case that explains another one.</summary>
    Reference,

    /// <summary>There is no result.</summary>
    NotMeasured,
}

/// <param name="Outcome">The comparison.</param>
/// <param name="Reported">Severity of the rule's finding, or null when it is silent.</param>
/// <param name="SeverityTooHigh">The rule says Error, but the operation neither breaks the running version nor
/// blocks others for a time that grows with the table.</param>
public sealed record Verdict(Outcome Outcome, Severity? Reported = null, bool SeverityTooHigh = false);

/// <summary>Compares what the rules say with what the lab measured (ADR-006).</summary>
public static class Verdicts
{
    /// <summary>Tables the analysis treats as large, because MC0011 looks at no others.</summary>
    private static readonly string[] LargeTables = ["orders", "order_notes"];

    /// <summary>SQL Server rejects an online operation in an edition without them. That is known before the deployment,
    /// unlike other errors, so a rule can be expected to say it.</summary>
    internal static bool IsNotInThisEdition(string error) => error.StartsWith($"{SqlServerCases.NotInThisEditionError}:", StringComparison.Ordinal);

    /// <param name="labCase">The case.</param>
    /// <param name="results">Its results, one per variant.</param>
    /// <param name="reported">Severity the rule gives the operation, or null when it is silent.</param>
    /// <param name="message">What the rule says; it may claim that the operation fails.</param>
    public static Verdict Of(LabCase labCase, IReadOnlyList<CaseResult> results, Severity? reported, string message = "")
    {
        if (labCase.Role == CaseRole.Reference)
            return new Verdict(Outcome.Reference);
        if (labCase.Advice == AdviceKind.Organizational)
            return new Verdict(Outcome.Organizational);

        if (results.Count == 0 || results.Any(result => !IsComplete(labCase, result)))
            return new Verdict(Outcome.NotMeasured, reported);

        if (labCase.Role == CaseRole.Advice)
        {
            return new Verdict(
                results.All(result => Keeps(labCase, result)) ? Outcome.AdviceWorks
                : results.All(result => EndsWithTheAnnouncedError(labCase, result)) ? Outcome.AdviceNamesError
                : Outcome.AdviceFails);
        }

        string? error = results.SelectMany(result => result.Steps).FirstOrDefault(step => step.Error is not null)?.Error;
        if (error is not null)
        {
            // Whoever runs the migration meets this error and nothing else, so another warning does not make up for it.
            string number = error.Split(':')[0];
            return new Verdict(
                message.Contains(number, StringComparison.Ordinal) ? Outcome.Confirmed
                : IsNotInThisEdition(error) ? Outcome.MissedRisk
                : Outcome.DoesNotRun,
                reported);
        }

        // One harmful variant is a reason to warn; an Error has to be right for everyone.
        bool harmful = results.Any(result => result.Steps.Any(step => IsRisk(labCase, step)));
        bool severityTooHigh = reported == Severity.Error && harmful && !results.All(result => result.Steps.Any(DeservesError));
        return new Verdict(
            (harmful, reported) switch
            {
                (true, null) => Outcome.MissedRisk,
                (true, _) => Outcome.Confirmed,
                (false, null) => Outcome.CorrectSilence,
                (false, _) => Outcome.FalseAlarm,
            },
            reported,
            severityTooHigh);
    }

    private static bool IsComplete(LabCase labCase, CaseResult result) =>
        result.Steps.Count > 0 && result.Steps.All(step =>
            step.Error is not null
            || (BreaksPreviousVersion(labCase.RuleId) ? step.BreaksPreviousVersion : step.WorkGrowsWithTable) is not null);

    /// <summary>What the rule warns about.</summary>
    private static bool IsRisk(LabCase labCase, StepResult step) => labCase.RuleId switch
    {
        _ when BreaksPreviousVersion(labCase.RuleId) => step.BreaksPreviousVersion == true,
        RuleIds.MC0006 when !labCase.HasNoLighterWay => step.BlocksWrites,
        RuleIds.MC0018 when !labCase.HasNoLighterWay => step.BlocksReads || step.BlocksWrites,
        _ => step.RewritesTable == true || BlocksForLong(step),
    };

    private static bool DeservesError(StepResult step) => step.BreaksPreviousVersion == true || BlocksForLong(step);

    private static bool BlocksForLong(StepResult step) =>
        (step.BlocksReads || step.BlocksWrites) && step.WorkGrowsWithTable == true;

    private static bool BreaksPreviousVersion(string ruleId) => ruleId is RuleIds.MC0001 or RuleIds.MC0002;

    private static bool EndsWithTheAnnouncedError(LabCase advice, CaseResult result) =>
        advice.AnnouncedError is { } number
        && result.Steps[^1].Error?.StartsWith($"{number}:", StringComparison.Ordinal) == true;

    private static bool Keeps(LabCase advice, CaseResult result)
    {
        if (result.Steps.Any(step => step.Error is not null))
            return false;

        // MC0018 warns about a short lock, so its advice must not take one either.
        bool Costs(StepResult step) =>
            BlocksForLong(step) || (advice.RuleId == RuleIds.MC0018 && (step.BlocksReads || step.BlocksWrites));

        return advice.Advice == AdviceKind.MovesCost
            ? !Costs(result.Steps[0]) && result.Steps.Skip(1).Any(Costs)
            : !result.Steps.Any(Costs);
    }

    /// <summary>What the rule of the case says about the case on this engine.</summary>
    public static IReadOnlyList<Diagnostic> Analyze(LabCase labCase, Evidence evidence) =>
        Analyze(labCase, evidence, ProfileOf(evidence), labCase.RuleId);

    /// <summary>The same for another rule or another configuration of the tool.</summary>
    public static IReadOnlyList<Diagnostic> Analyze(LabCase labCase, Evidence evidence, ProviderProfile profile, string ruleId)
    {
        MigrationInfo[] migrations =
        [
            .. labCase.Migrations.Select((migration, i) => new MigrationInfo(
                $"{labCase.Id}-{i + 1}",
                migration.Operations(profile.ActiveProvider),
                downOperations: [],
                providerPackageVersion: Version.Parse(evidence.ProviderVersion),
                efCoreVersion: Version.Parse(evidence.EfCore))),
        ];
        HashSet<string> measured = [.. migrations.Zip(labCase.Migrations).Where(pair => pair.Second.Measured).Select(pair => pair.First.Id)];
        return
        [
            .. MigrationAnalyzer.CreateDefault()
                .Analyze(migrations, new AnalysisContext(profile, LargeTables))
                .Diagnostics.Where(d => d.RuleId == ruleId && measured.Contains(d.MigrationId)),
        ];
    }

    public static Verdict Of(LabCase labCase, Evidence evidence) => Of(labCase, evidence, ProfileOf(evidence));

    /// <summary>The same for another configuration of the tool.</summary>
    public static Verdict Of(LabCase labCase, Evidence evidence, ProviderProfile profile)
    {
        IReadOnlyList<Diagnostic> found = Analyze(labCase, evidence, profile, labCase.RuleId);
        return Of(
            labCase,
            [.. evidence.Cases.Where(result => result.Id == labCase.Id)],
            found.Count == 0 ? null : found.Max(d => d.Severity),
            string.Join('\n', found.Select(d => d.Message)));
    }

    /// <summary>What the rules know about the server of these results.</summary>
    public static ProviderProfile ProfileOf(Evidence evidence) =>
        LabEngine.Find(evidence.Engine).Profile(evidence.Server, evidence.Provider);
}
