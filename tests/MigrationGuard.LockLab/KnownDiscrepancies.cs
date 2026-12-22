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
    private static readonly Resolution NewTable = new("e2",
        "The table was created in the same migration, so nobody else can use it yet. Only MC0003 knows that today.");

    private static readonly Resolution StableDefault = new("e2",
        "PostgreSQL evaluates the expression once and does not rewrite the table. The rule trusts only constants.");

    private static readonly Resolution OneTransaction = new("e3",
        "Statements of one migration share a transaction, so the strong lock of `NOT VALID` is held through the validation. "
        + "The steps work when they are in separate transactions.");

    private static readonly Resolution ClrTypeOnly = new("e2",
        "The column type stays the same, so the database has nothing to convert.");

    private static readonly Resolution SessionTimeZone = new("e2",
        "The table is rewritten unless the time zone of the session is UTC, so the claim is not true for everyone.");

    private static readonly Resolution ShortLock = new("e2",
        "The lock is strong, but it does not last longer on a larger table.");

    public static IReadOnlyDictionary<Discrepancy, Resolution> All { get; } = new Dictionary<Discrepancy, Resolution>
    {
        [PostgreSql("mc0004-new-table", DiscrepancyKind.FalseAlarm)] = NewTable,
        [PostgreSql("mc0004-advice-one-migration", DiscrepancyKind.AdviceFails)] = OneTransaction,
        [PostgreSql("mc0005-timestamptz-to-timestamp", DiscrepancyKind.SeverityTooHigh)] = SessionTimeZone,
        [PostgreSql("mc0005-timestamp-to-timestamptz", DiscrepancyKind.SeverityTooHigh)] = SessionTimeZone,
        [PostgreSql("mc0005-clr-type-only", DiscrepancyKind.FalseAlarm)] = ClrTypeOnly,
        [PostgreSql("mc0005-new-table", DiscrepancyKind.FalseAlarm)] = NewTable,
        [PostgreSql("mc0006-new-tables", DiscrepancyKind.FalseAlarm)] = NewTable,
        [PostgreSql("mc0006-inline", DiscrepancyKind.MissedRisk)] = new("c4",
            "The rule looks only at foreign keys added by an operation of their own. Whether to report this one is decided "
            + "together with the numbers from real projects."),
        [PostgreSql("mc0006-advice-one-migration", DiscrepancyKind.AdviceFails)] = OneTransaction,
        [PostgreSql("mc0011-now", DiscrepancyKind.FalseAlarm)] = StableDefault,
        [PostgreSql("mc0011-current-timestamp", DiscrepancyKind.FalseAlarm)] = StableDefault,
        [PostgreSql("mc0011-current-date", DiscrepancyKind.FalseAlarm)] = StableDefault,
        [PostgreSql("mc0011-transaction-timestamp", DiscrepancyKind.FalseAlarm)] = StableDefault,
        [PostgreSql("mc0011-statement-timestamp", DiscrepancyKind.FalseAlarm)] = StableDefault,
        [PostgreSql("mc0011-now-at-utc", DiscrepancyKind.FalseAlarm)] = StableDefault,
        [PostgreSql("mc0011-current-timestamp-at-utc", DiscrepancyKind.FalseAlarm)] = StableDefault,
        [PostgreSql("mc0011-number", DiscrepancyKind.FalseAlarm)] = StableDefault,
        [PostgreSql("mc0011-negative-decimal", DiscrepancyKind.FalseAlarm)] = StableDefault,
        [PostgreSql("mc0011-true", DiscrepancyKind.FalseAlarm)] = StableDefault,
        [PostgreSql("mc0011-false", DiscrepancyKind.FalseAlarm)] = StableDefault,
        [PostgreSql("mc0011-text", DiscrepancyKind.FalseAlarm)] = StableDefault,
        [PostgreSql("mc0011-cast-text", DiscrepancyKind.FalseAlarm)] = StableDefault,
        [PostgreSql("mc0011-cast-jsonb", DiscrepancyKind.FalseAlarm)] = StableDefault,
        [PostgreSql("mc0011-cast-uuid", DiscrepancyKind.FalseAlarm)] = StableDefault,
        [PostgreSql("mc0011-cast-date", DiscrepancyKind.FalseAlarm)] = StableDefault,
        [PostgreSql("mc0011-cast-timestamp", DiscrepancyKind.FalseAlarm)] = StableDefault,
        [PostgreSql("mc0011-cast-timestamptz", DiscrepancyKind.FalseAlarm)] = StableDefault,
        [PostgreSql("mc0011-cast-interval", DiscrepancyKind.FalseAlarm)] = StableDefault,
        [PostgreSql("mc0011-cast-numeric", DiscrepancyKind.FalseAlarm)] = StableDefault,
        [PostgreSql("mc0011-cast-int-array", DiscrepancyKind.FalseAlarm)] = StableDefault,
        [PostgreSql("mc0011-cast-text-array", DiscrepancyKind.FalseAlarm)] = StableDefault,
        [PostgreSql("mc0011-cast-uuid-array", DiscrepancyKind.FalseAlarm)] = StableDefault,
        [PostgreSql("mc0011-new-table", DiscrepancyKind.FalseAlarm)] = NewTable,
        [PostgreSql("mc0011-advice-nullable-first", DiscrepancyKind.AdviceFails)] = new("e2",
            "The last step is what MC0004 warns about: it reads every row while others wait. The advice has to say how to avoid that."),
        [PostgreSql("mc0012-new-table", DiscrepancyKind.FalseAlarm)] = NewTable,
        [PostgreSql("mc0012-advice-one-migration", DiscrepancyKind.AdviceFails)] = OneTransaction,
        [PostgreSql("mc0013-new-table", DiscrepancyKind.FalseAlarm)] = NewTable,
        [PostgreSql("mc0014-new-table", DiscrepancyKind.FalseAlarm)] = NewTable,
        [PostgreSql("mc0014-advice-identity", DiscrepancyKind.AdviceFails)] = new("e2",
            "PostgreSQL accepts an identity only on a column that is already NOT NULL. The advice does not say so."),
        [PostgreSql("mc0015-new-table", DiscrepancyKind.FalseAlarm)] = NewTable,
        [PostgreSql("mc0018-drop-index", DiscrepancyKind.SeverityTooHigh)] = ShortLock,
        [PostgreSql("mc0018-drop-index-concurrently", DiscrepancyKind.SeverityTooHigh)] = ShortLock,
        [PostgreSql("mc0018-new-table", DiscrepancyKind.FalseAlarm)] = NewTable,

        [MySql("mc0004-new-table", DiscrepancyKind.FalseAlarm)] = NewTable,
        [MySql("mc0005-clr-type-only", DiscrepancyKind.FalseAlarm)] = ClrTypeOnly,
        [MySql("mc0005-new-table", DiscrepancyKind.FalseAlarm)] = NewTable,
        [MySql("mc0006-new-tables", DiscrepancyKind.FalseAlarm)] = NewTable,
        [MySql("mc0012-add-check", DiscrepancyKind.MissedRisk)] = new("e2",
            "MySQL copies the table to check the constraint, and writes wait for the copy."),
        [MySql("mc0013-new-table", DiscrepancyKind.FalseAlarm)] = NewTable,
        [MySql("mc0014-new-table", DiscrepancyKind.FalseAlarm)] = NewTable,
        [MySql("mc0014-advice-later", DiscrepancyKind.AdviceFails)] = new("e2",
            "Making an existing column AUTO_INCREMENT copies the table and blocks writes, too. The advice only moves the cost."),
    };

    private static Discrepancy PostgreSql(string caseId, DiscrepancyKind kind) => new(LabEngine.PostgreSql.Name, caseId, kind);

    private static Discrepancy MySql(string caseId, DiscrepancyKind kind) => new(LabEngine.MySql.Name, caseId, kind);
}
