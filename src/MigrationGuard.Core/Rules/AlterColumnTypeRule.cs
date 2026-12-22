using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace MigrationGuard.Core;

/// <summary>
/// MC0005 — changing a column's type. This rewrites the whole table (under ACCESS EXCLUSIVE on
/// PostgreSQL) except for binary-coercible changes the provider profile recognizes as no-rewrite
/// (e.g. widening a varchar). Provider-aware. Default severity: Error, or Warning when the profile says that
/// the rewrite depends on something the migration does not show.
/// </summary>
internal sealed class AlterColumnTypeRule : IMigrationRule
{
    public string Id => RuleIds.MC0005;

    public IEnumerable<Diagnostic> Analyze(MigrationInfo migration, AnalysisContext ctx)
    {
        if (!ctx.Provider.AnalyzesColumnTypeChange)
            yield break;

        foreach (MigrationOperation op in Ops.OnExistingTables(migration.UpOperations))
        {
            if (op is not AlterColumnOperation alter || alter.OldColumn is null)
                continue;

            if (!IsTypeChange(alter))
                continue;

            RewriteRisk rewrites = ctx.Provider.ColumnTypeChangeRewrites(alter.OldColumn.ColumnType, alter.ColumnType);
            if (rewrites == RewriteRisk.None)
                continue;

            yield return new Diagnostic(
                Id,
                rewrites == RewriteRisk.Certain ? Severity.Error : Severity.Warning,
                migration.Id,
                $"Changes the type of column \"{alter.Name}\" on \"{alter.Table}\". {ctx.Provider.ColumnTypeChangeRisk(rewrites)}",
                ctx.Provider.ColumnTypeChangeSafeAlternative,
                RuleDocs.Link(Id),
                migration.LocationOf(op));
        }
    }

    private static bool IsTypeChange(AlterColumnOperation alter)
    {
        bool columnTypeChanged =
            !string.Equals(alter.ColumnType, alter.OldColumn!.ColumnType, StringComparison.OrdinalIgnoreCase);

        // The CLR type matters only without a column type: an int that becomes an enum stays an int column.
        return columnTypeChanged || (alter.ColumnType is null && alter.ClrType != alter.OldColumn.ClrType);
    }
}
