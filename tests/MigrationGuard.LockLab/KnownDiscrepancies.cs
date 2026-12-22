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
/// <param name="Edition">The <see cref="LabServer.Edition"/> they disagree on.</param>
public sealed record Discrepancy(string Engine, string CaseId, DiscrepancyKind Kind, string? Edition = null)
{
    /// <summary>Every disagreement in one file.</summary>
    public static IEnumerable<Discrepancy> In(Evidence evidence)
    {
        foreach (LabCase labCase in LabEngine.Find(evidence.Engine).CasesFor(evidence.Server))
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
                yield return new Discrepancy(evidence.Engine, labCase.Id, found, evidence.Edition);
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
    private static readonly Resolution InlineForeignKey = new("c4",
        "The rule looks only at foreign keys added by an operation of their own. Whether to report this one is decided "
        + "together with the numbers from real projects.");

    private static readonly Resolution SilentRule = new("e5b", "The rule does not look at SQL Server.");

    private static readonly Resolution NotAloneInTheTransaction = new("e5b",
        "The rule is silent about every online index, but one is only online when no earlier statement of the transaction "
        + "locked a table.");

    private static readonly Resolution UnmentionedEdition = new("e5b",
        "The advice needs an edition with online operations, and the rule does not say what to do without one.");

    private static readonly Resolution UnmentionedCost = new("e5b",
        "The advice does not say that its last step reads every row under the same lock.");

    private static readonly Resolution UnknownEdition = new("e6", "The rule does not know the edition.");

    public static IReadOnlyDictionary<Discrepancy, Resolution> All { get; } = new Dictionary<Discrepancy, Resolution>(
    [
        new(new(LabEngine.PostgreSql.Name, "mc0006-inline", DiscrepancyKind.MissedRisk), InlineForeignKey),

        .. OnSqlServer(InlineForeignKey, DiscrepancyKind.MissedRisk, SqlServerLab.Editions, "mc0006-inline"),
        .. OnSqlServer(SilentRule, DiscrepancyKind.MissedRisk, SqlServerLab.Editions,
        [
            .. SqlServerCases.HeavyTypeChanges.Select(change => SqlServerCases.ChangeTypeId(change.From, change.To)),
            "mc0013-stored", "mc0014-identity", "mc0014-identity-strategy", "mc0015-unique-constraint",
        ]),
        .. OnSqlServer(NotAloneInTheTransaction, DiscrepancyKind.MissedRisk, [SqlServerLab.Enterprise],
            "mc0003-online-twice", "mc0003-online-after-add-column", "mc0003-online-after-other-table", "mc0003-online-after-new-child",
            "mc0003-online-after-update"),
        .. OnSqlServer(UnmentionedCost, DiscrepancyKind.AdviceFails, SqlServerLab.Editions,
            "mc0006-advice", "mc0011-advice-nullable-first", "mc0012-advice"),
        .. OnSqlServer(UnmentionedEdition, DiscrepancyKind.AdviceFails, [SqlServerLab.Standard],
            "mc0003-advice-online", "mc0003-advice-raw", "mc0004-advice-online", "mc0004-advice-online-raw"),
        .. OnSqlServer(UnknownEdition, DiscrepancyKind.FalseAlarm, [SqlServerLab.Enterprise], [.. SqlServerCases.RuntimeConstantIds]),
        .. OnSqlServer(UnknownEdition, DiscrepancyKind.MissedRisk, [SqlServerLab.Standard],
            "mc0003-online", "mc0003-online-new-table", "mc0003-online-twice", "mc0003-online-after-add-column",
            "mc0003-online-after-other-table", "mc0003-online-before-add-column", "mc0003-online-after-new-table",
            "mc0003-online-after-new-child", "mc0003-online-after-lock-timeout", "mc0003-online-after-insert",
            "mc0003-online-after-update"),
    ]);

    private static IEnumerable<KeyValuePair<Discrepancy, Resolution>> OnSqlServer(
        Resolution resolution, DiscrepancyKind kind, string[] editions, params string[] caseIds) =>
        from caseId in caseIds
        from edition in editions
        select KeyValuePair.Create(new Discrepancy(LabEngine.SqlServer.Name, caseId, kind, edition), resolution);
}
