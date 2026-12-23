using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace MigrationGuard.Core;

/// <summary>
/// MC0010 — raw <see cref="SqlOperation"/>s MigrationGuard cannot analyze; surfaced once per migration so
/// a human knows it was not fully checked. Operations made only of statements the tool itself recommends
/// (<see cref="Ops.IsUnanalyzedSql"/>) do not count. As a best-effort hint only, it scans the SQL text for a
/// CREATE INDEX that blocks writes. No SQL parsing (SPEC §8). Provider-agnostic. Severity: Info.
/// </summary>
internal sealed class RawSqlRule : IMigrationRule
{
    public string Id => RuleIds.MC0010;

    public IEnumerable<Diagnostic> Analyze(MigrationInfo migration, AnalysisContext ctx)
    {
        SqlOperation[] unrecognized = migration.UpOperations
            .OfType<SqlOperation>()
            .Where(sql => Ops.IsUnanalyzedSql(sql, migration, ctx))
            .ToArray();
        if (unrecognized.Length == 0)
            yield break;

        string message =
            $"Raw SQL that MigrationGuard cannot analyze ({unrecognized.Length} operation(s)) — review it manually; " +
            "this migration was not fully checked.";
        if (unrecognized.Select(sql => ctx.Provider.RawIndexHint(Ops.ExecutedSql(sql, ctx.Provider))).FirstOrDefault(hint => hint is not null) is { } hint)
            message += $" Hint: {hint}";

        yield return new Diagnostic(
            Id,
            Severity.Info,
            migration.Id,
            message,
            null,
            RuleDocs.Link(Id),
            migration.LocationOf(unrecognized[0]));
    }
}
