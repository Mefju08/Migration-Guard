using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace MigrationGuard.Core;

/// <summary>
/// MC0017 — a non-unique index over more than three columns. This is a design guideline (borrowed from
/// strong_migrations), not a documented database locking fact: wide non-unique indexes cost write
/// throughput and storage while rarely being used beyond their leading columns. Unique indexes are
/// exempt — their width is dictated by the constraint. Provider-agnostic. Severity: Info.
/// </summary>
internal sealed class WideIndexRule : IMigrationRule
{
    /// <summary>Column count above which a non-unique index is reported.</summary>
    public const int MaxRecommendedColumns = 3;

    public string Id => RuleIds.MC0017;

    public IEnumerable<Diagnostic> Analyze(MigrationInfo migration, AnalysisContext ctx)
    {
        foreach (MigrationOperation op in migration.UpOperations)
        {
            // Columns is declared `null!` by EF, so match through it rather than dereferencing:
            // an operation built without columns must not take the whole run down.
            if (op is CreateIndexOperation { IsUnique: false, Columns.Length: > MaxRecommendedColumns } index)
            {
                yield return new Diagnostic(
                    Id,
                    Severity.Info,
                    migration.Id,
                    $"Index \"{index.Name}\" on \"{index.Table}\" covers {index.Columns.Length} columns. Non-unique indexes are usually best kept to {MaxRecommendedColumns} columns or fewer.",
                    "Drop the columns the index does not actually need — the leading columns generally carry the selectivity.",
                    RuleDocs.Link(Id),
                    migration.LocationOf(op));
            }
        }
    }
}
