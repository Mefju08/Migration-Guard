using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace MigrationGuard.Core;

/// <summary>
/// MC0009 — Up backfills data (an UPDATE) but Down drops that column/table or deletes rows from that table, so
/// rolling back would irreversibly lose the backfilled data. A plain add/drop pair is fine and is not flagged, and
/// neither is a Down that destroys something else.
/// Provider-agnostic. Default severity: Warning.
/// </summary>
internal sealed class IrreversibleDownRule : IMigrationRule
{
    public string Id => RuleIds.MC0009;

    public IEnumerable<Diagnostic> Analyze(MigrationInfo migration, AnalysisContext ctx)
    {
        MigrationOperation[] destructive = migration.DownOperations.Where(Ops.IsDestructive).ToArray();
        // After a rename Up and Down use different names for one column, so the names prove nothing. SQL Server renames
        // with sp_rename, the others with RENAME.
        bool renames = migration.UpOperations.Concat(migration.DownOperations)
            .Any(op => op is RenameColumnOperation or RenameTableOperation
                || (op is SqlOperation sql && Ops.Mentions(sql.Sql, "RENAME")));

        MigrationOperation? backfill = migration.UpOperations.FirstOrDefault(up =>
            Ops.IsBackfill(up) && destructive.Any(down => renames || CanDestroy(down, up)));

        if (backfill is not null)
        {
            yield return new Diagnostic(
                Id,
                Severity.Warning,
                migration.Id,
                "Up backfills data but Down drops/deletes it; rolling this migration back would irreversibly lose the backfilled data.",
                "Make Down preserve data, or accept that this migration is not safely reversible and document it.",
                RuleDocs.Link(Id),
                migration.LocationOf(backfill));
        }
    }

    /// <summary>False only when the names show that <paramref name="down"/> leaves the backfilled data alone.</summary>
    private static bool CanDestroy(MigrationOperation down, MigrationOperation backfill)
    {
        string? column = (down as DropColumnOperation)?.Name;
        return (down, backfill) switch
        {
            (SqlOperation, SqlOperation) => true,
            (SqlOperation sql, _) => MentionsName(sql.Sql, Ops.TableOf(backfill)),
            (_, SqlOperation sql) => MentionsName(sql.Sql, Ops.TableOf(down)) && MentionsName(sql.Sql, column),
            _ => MayBeSameTable(Ops.QualifiedTableOf(down), Ops.QualifiedTableOf(backfill))
                && (column is null || ((UpdateDataOperation)backfill).Columns?.Contains(column) != false),
        };
    }

    /// <summary>True when the text contains the name as a whole word. Without a name there is nothing to rule out.</summary>
    private static bool MentionsName(string sql, string? name) =>
        name is null
        || Regex.IsMatch(sql, $@"(?<!\w){Regex.Escape(name)}(?!\w)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>A table without a schema is in the default one, whose name the migration does not show.</summary>
    private static bool MayBeSameTable((string? Schema, string? Name)? first, (string? Schema, string? Name)? second) =>
        first?.Name == second?.Name
        && (first?.Schema is null || second?.Schema is null || first?.Schema == second?.Schema);
}
