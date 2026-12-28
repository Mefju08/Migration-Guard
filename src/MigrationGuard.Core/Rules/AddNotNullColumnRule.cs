using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace MigrationGuard.Core;

/// <summary>
/// MC0011 — adding a NOT NULL column with a default to a large table. On PostgreSQL 11+ a default that is
/// evaluated once is metadata-only and safe; a volatile one rewrites the table. Only fires for tables
/// declared large and only where the provider profile says the operation rewrites. Default severity: Warning, on
/// SQL Server without the features of Enterprise Error.
/// </summary>
internal sealed class AddNotNullColumnRule : IMigrationRule
{
    public string Id => RuleIds.MC0011;

    public IEnumerable<Diagnostic> Analyze(MigrationInfo migration, AnalysisContext ctx)
    {
        if (!ctx.Provider.AnalyzesAddNotNullColumnWithDefault)
            yield break;

        foreach (MigrationOperation op in Ops.OnExistingTables(migration.UpOperations))
        {
            if (op is not AddColumnOperation add || add.IsNullable)
                continue;

            // The provider leaves the default of an identity column out, and MC0014 reports the column.
            if (ctx.Provider.IsIdentityColumn(add))
                continue;

            bool hasDefault = add.DefaultValue is not null || !string.IsNullOrEmpty(add.DefaultValueSql);
            if (!hasDefault || !ctx.IsLargeTable(add.Table))
                continue;

            string? expression = string.IsNullOrEmpty(add.DefaultValueSql) ? null : add.DefaultValueSql;
            RewriteRisk rewrites = ctx.Provider.AddNotNullColumnWithDefaultRewrites(
                ColumnHistory.NamedTypeOf(new ColumnDefinition(add, migration)) ?? ctx.Provider.DefaultColumnType(add), expression);
            if (rewrites == RewriteRisk.None)
                continue;

            yield return new Diagnostic(
                Id,
                ctx.Provider.AddNotNullColumnWithDefaultSeverity,
                migration.Id,
                $"Adds NOT NULL column \"{add.Name}\" with a default to large table \"{add.Table}\"; this {(rewrites == RewriteRisk.Certain ? "rewrites" : "may rewrite")} the entire table.",
                ctx.Provider.AddNotNullColumnWithDefaultSafeAlternative,
                RuleDocs.Link(Id),
                migration.LocationOf(op));
        }
    }
}
