namespace MigrationGuard.LockLab;

public enum DiscrepancyKind
{
    FalseAlarm,
    SeverityTooHigh,
    MissedRisk,
    AdviceFails,
}

/// <summary>A place where a rule and the measurement disagree.</summary>
/// <param name="Engine">Name of the <see cref="LabEngine"/>.</param>
/// <param name="CaseId">Id of the <see cref="LabCase"/>.</param>
/// <param name="Kind">How they disagree.</param>
public sealed record Discrepancy(string Engine, string CaseId, DiscrepancyKind Kind)
{
    /// <summary>Every disagreement in one file.</summary>
    public static IEnumerable<Discrepancy> In(Evidence evidence)
    {
        foreach (LabCase labCase in LabEngine.Find(evidence.Engine).CasesFor(evidence.Version))
        {
            if (evidence.Cases.All(result => result.Id != labCase.Id))
                continue;

            Verdict verdict = Verdicts.Of(labCase, evidence);
            DiscrepancyKind? kind = verdict.Outcome switch
            {
                Outcome.FalseAlarm => DiscrepancyKind.FalseAlarm,
                Outcome.MissedRisk => DiscrepancyKind.MissedRisk,
                Outcome.AdviceFails => DiscrepancyKind.AdviceFails,
                _ => verdict.SeverityTooHigh ? DiscrepancyKind.SeverityTooHigh : null,
            };
            if (kind is { } found)
                yield return new Discrepancy(evidence.Engine, labCase.Id, found);
        }
    }
}

/// <param name="Stage">The stage of docs/plans/evidence/PLAN.md that removes the disagreement or decides about it.</param>
/// <param name="Note">What is wrong, for the reader of the matrix.</param>
public sealed record Resolution(string Stage, string Note);

/// <summary>
/// The disagreements we know about and what will happen to them. A test fails for a disagreement that is not
/// here, and for an entry that no longer exists.
/// </summary>
public static class KnownDiscrepancies
{
    private static readonly Resolution OneTransaction = new("e3",
        "Statements of one migration share a transaction, so the strong lock of `NOT VALID` is held through the validation. "
        + "The steps work when they are in separate transactions.");

    public static IReadOnlyDictionary<Discrepancy, Resolution> All { get; } = new Dictionary<Discrepancy, Resolution>
    {
        [PostgreSql("mc0004-advice-one-migration", DiscrepancyKind.AdviceFails)] = OneTransaction,
        [PostgreSql("mc0006-inline", DiscrepancyKind.MissedRisk)] = new("c4",
            "The rule looks only at foreign keys added by an operation of their own. Whether to report this one is decided "
            + "together with the numbers from real projects."),
        [PostgreSql("mc0006-advice-one-migration", DiscrepancyKind.AdviceFails)] = OneTransaction,
        [PostgreSql("mc0012-advice-one-migration", DiscrepancyKind.AdviceFails)] = OneTransaction,
    };

    private static Discrepancy PostgreSql(string caseId, DiscrepancyKind kind) => new(LabEngine.PostgreSql.Name, caseId, kind);
}
