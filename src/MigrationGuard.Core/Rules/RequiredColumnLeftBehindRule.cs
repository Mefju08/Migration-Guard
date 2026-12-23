using MigrationGuard.Core.Release;

namespace MigrationGuard.Core;

/// <summary>
/// MC0019 — the new version stops mapping a required column that stays in the database, so its INSERTs do not name the
/// column. Without a default the database rejects them; when the migration allows NULL instead, the old version cannot
/// read the new rows. Which columns these are is not in the operations but in the models, so the CLI and the test package
/// find them before the analysis (<see cref="ColumnsLeftBehind"/>).
/// </summary>
internal sealed class RequiredColumnLeftBehindRule : IMigrationRule
{
    public string Id => RuleIds.MC0019;

    public IEnumerable<Diagnostic> Analyze(MigrationInfo migration, AnalysisContext ctx)
    {
        foreach (ColumnLeftBehind column in ctx.LeftBehind?.Columns ?? [])
        {
            if (column.MigrationId != migration.Id)
                continue;

            string what = $"The new version no longer maps column \"{column.Column}\" of \"{column.Table}\", which";
            (Severity severity, string message, string advice) = column.MadeNullableBy is null
                ? (ctx.Provider.InsertWithoutRequiredColumnSeverity,
                    $"{what} stays in the database as NOT NULL without a default. {ctx.Provider.InsertWithoutRequiredColumnEffect}",
                    "Give the column a default in this migration: AlterColumn with defaultValue. ")
                : (ctx.Provider.NullInRequiredColumnSeverity,
                    $"{what} now allows NULL. The old version requires a value and fails when it reads a row that the new version added.",
                    "Keep the column required and give it a default instead: AlterColumn with nullable: false and defaultValue. ");
            yield return new Diagnostic(
                Id,
                severity,
                migration.Id,
                message,
                advice + "Use a value the old version can read, and drop the column in a later release.",
                RuleDocs.Link(Id),
                column.MadeNullableBy is null ? null : migration.LocationOf(column.MadeNullableBy));
        }
    }
}
