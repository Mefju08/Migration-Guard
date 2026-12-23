using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace MigrationGuard.Core;

/// <summary>
/// MC0004 — making an existing column NOT NULL. The risk wording, severity and safe path are
/// provider-supplied (PostgreSQL: full scan under ACCESS EXCLUSIVE, SQL Server: the same under Sch-M, both Error;
/// MySQL: a rebuild that lets others write, Warning). Fires only where <see cref="ProviderProfile.AnalyzesSetNotNull"/> is
/// set, and not when an earlier operation already made the column NOT NULL.
/// </summary>
internal sealed class SetNotNullRule : IMigrationRule
{
    public string Id => RuleIds.MC0004;

    public IEnumerable<Diagnostic> Analyze(MigrationInfo migration, AnalysisContext ctx)
    {
        if (!ctx.Provider.AnalyzesSetNotNull)
            yield break;

        foreach (MigrationOperation op in Ops.OnExistingTables(migration.UpOperations))
        {
            if (op is AlterColumnOperation alter && alter is { IsNullable: false, OldColumn.IsNullable: true }
                && !IsAlreadyNotNull(alter, migration, ctx))
            {
                RewriteRisk typeChange = AlterColumnTypeRule.Assess(alter, migration, ctx).Rewrites;
                yield return new Diagnostic(
                    Id,
                    ctx.Provider.SetNotNullSeverity,
                    migration.Id,
                    $"Makes column \"{alter.Name}\" on \"{alter.Table}\" NOT NULL. {ctx.Provider.SetNotNullRiskWith(typeChange)}",
                    ctx.Provider.SetNotNullSafeAlternative,
                    RuleDocs.Link(Id),
                    migration.LocationOf(op));
            }
        }
    }

    /// <summary>True when an earlier operation made the column NOT NULL, so that this one costs nothing.</summary>
    private static bool IsAlreadyNotNull(AlterColumnOperation alter, MigrationInfo migration, AnalysisContext ctx) =>
        ctx.ColumnBefore(migration, alter) is { Column.IsNullable: false }
        && !(ctx.Provider.BackfillReadsNotNullColumn && (alter.DefaultValue is not null || !string.IsNullOrEmpty(alter.DefaultValueSql)));
}
