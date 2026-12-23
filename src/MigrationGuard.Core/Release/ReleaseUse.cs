namespace MigrationGuard.Core.Release;

/// <param name="Explanation">Sentences for the finding; empty when there was no comparison.</param>
internal sealed record ReleaseUse(ReleaseVerdict Verdict, string Explanation)
{
    public static readonly ReleaseUse NotCompared = new(ReleaseVerdict.NotCompared, "");
}
