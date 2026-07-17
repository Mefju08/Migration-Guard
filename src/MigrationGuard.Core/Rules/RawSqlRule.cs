using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace MigrationGuard.Core;

/// <summary>
/// MC0010 — a raw <see cref="SqlOperation"/> MigrationGuard cannot analyze; surfaced so a human knows
/// the migration was not fully checked. As a best-effort hint only, it scans the SQL text for a
/// CREATE INDEX without CONCURRENTLY. No SQL parsing (SPEC §8). Provider-agnostic. Severity: Info.
/// </summary>
internal sealed class RawSqlRule : IMigrationRule
{
    public string Id => RuleIds.MC0010;

    public IEnumerable<Diagnostic> Analyze(MigrationInfo migration, AnalysisContext ctx)
    {
        foreach (MigrationOperation op in migration.UpOperations)
        {
            if (op is not SqlOperation sql)
                continue;

            string message = "Raw SQL that MigrationGuard cannot analyze — review it manually; this migration was not fully checked.";
            if (Ops.LooksLikeCreateIndexWithoutConcurrently(sql.Sql))
                message += " Hint: the SQL appears to CREATE INDEX without CONCURRENTLY.";

            yield return new Diagnostic(
                Id,
                Severity.Info,
                migration.Id,
                message,
                null,
                RuleDocs.Link(Id));
        }
    }
}
