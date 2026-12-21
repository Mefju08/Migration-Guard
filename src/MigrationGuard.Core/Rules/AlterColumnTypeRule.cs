using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace MigrationGuard.Core;

/// <summary>
/// MC0005 — changing a column's type. This rewrites the whole table (under ACCESS EXCLUSIVE on
/// PostgreSQL) except for binary-coercible changes the provider profile recognizes as no-rewrite
/// (e.g. widening a varchar). Provider-aware. Default severity: Error.
/// </summary>
internal sealed class AlterColumnTypeRule : IMigrationRule
{
    public string Id => RuleIds.MC0005;

    public IEnumerable<Diagnostic> Analyze(MigrationInfo migration, AnalysisContext ctx)
    {
        if (!ctx.Provider.AnalyzesColumnTypeChange)
            yield break;

        foreach (MigrationOperation op in migration.UpOperations)
        {
            if (op is not AlterColumnOperation alter || alter.OldColumn is null)
                continue;

            if (!IsTypeChange(alter))
                continue;

            if (!ctx.Provider.ColumnTypeChangeRequiresRewrite(alter.OldColumn.ColumnType, alter.ColumnType))
                continue;

            yield return new Diagnostic(
                Id,
                Severity.Error,
                migration.Id,
                $"Changes the type of column \"{alter.Name}\" on \"{alter.Table}\". This rewrites the whole table under a heavy lock.",
                ctx.Provider.ColumnTypeChangeSafeAlternative,
                RuleDocs.Link(Id),
                migration.LocationOf(op));
        }
    }

    private static bool IsTypeChange(AlterColumnOperation alter)
    {
        bool clrChanged = alter.ClrType != alter.OldColumn!.ClrType;
        bool columnTypeChanged =
            (alter.ColumnType is not null || alter.OldColumn.ColumnType is not null) &&
            !string.Equals(alter.ColumnType, alter.OldColumn.ColumnType, StringComparison.OrdinalIgnoreCase);

        return clrChanged || columnTypeChanged;
    }
}
