using Microsoft.EntityFrameworkCore.Migrations.Operations;
using MigrationGuard.Core.Release;

namespace MigrationGuard.Core;

/// <summary>
/// The finding of MC0001 and MC0002 for an operation that takes a column or table away from the running version. How
/// severe it is depends on what the release says about the object (ADR-007).
/// </summary>
internal static class ReleaseFinding
{
    private const string AdviceForADoubt =
        "Look at these places. If one of them uses it, stop using it there and deploy that first; if none does, acknowledge it " +
        "with [SafeToRun], which covers every operation of this rule in the migration.";

    /// <param name="what">The operation, as a sentence.</param>
    /// <param name="risk">What it does to a version that uses the object, as a sentence.</param>
    /// <param name="advice">The way without that risk.</param>
    /// <param name="adviceWhenMapped">Added to the advice when the release maps the object.</param>
    public static Diagnostic Create(
        string ruleId,
        MigrationInfo migration,
        MigrationOperation operation,
        AnalysisContext ctx,
        string what,
        string risk,
        string advice,
        string adviceWhenMapped = "")
    {
        ReleaseUse? use = ctx.Release?.Of(operation);
        (Severity severity, string message, string? safe) = use?.Verdict switch
        {
            null or ReleaseVerdict.NotCompared => (Severity.Error, $"{what} {risk}", advice),
            ReleaseVerdict.StillMapped => (Severity.Error, $"{what} {use.Explanation} {risk}", advice + adviceWhenMapped),
            ReleaseVerdict.NeverMapped => (Severity.Error, $"{what} {risk} {use.Explanation}", advice),
            ReleaseVerdict.Unconfirmed => (Severity.Warning, $"{what} {use.Explanation}", AdviceForADoubt),
            ReleaseVerdict.NotUsed => (Severity.None, $"{what} {use.Explanation}", (string?)null),
            _ => throw new ArgumentOutOfRangeException(nameof(operation), use?.Verdict, "Unknown verdict."),
        };
        return new Diagnostic(
            ruleId, severity, migration.Id, message, safe, RuleDocs.Link(ruleId), migration.LocationOf(operation))
        {
            Release = use?.Verdict,
        };
    }
}
