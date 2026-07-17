using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace MigrationGuard.Core;

/// <summary>
/// MC0016 — introducing a column whose type the provider's own documentation discourages (PostgreSQL's
/// <c>json</c>, for which the docs recommend <c>jsonb</c> for most applications). Covers both adding
/// such a column and altering an existing column into that type. Provider-aware. Default severity:
/// Warning — this encodes only the documented recommendation, not an unverified claim about query
/// behavior (see docs/rules/MC0016.md).
/// </summary>
internal sealed class JsonColumnRule : IMigrationRule
{
    public string Id => RuleIds.MC0016;

    public IEnumerable<Diagnostic> Analyze(MigrationInfo migration, AnalysisContext ctx)
    {
        foreach (MigrationOperation op in migration.UpOperations)
        {
            ColumnOperation? column = FindNewlyDiscouragedColumn(op, ctx.Provider);
            if (column is null)
                continue;

            yield return new Diagnostic(
                Id,
                Severity.Warning,
                migration.Id,
                $"Column \"{column.Name}\" on \"{column.Table}\" uses type \"{column.ColumnType}\". {ctx.Provider.DisplayName} documentation recommends jsonb for most applications.",
                ctx.Provider.JsonColumnSafeAlternative,
                RuleDocs.Link(Id));
        }
    }

    private static ColumnOperation? FindNewlyDiscouragedColumn(MigrationOperation op, ProviderProfile provider) => op switch
    {
        AddColumnOperation add when provider.IsDiscouragedJsonColumnType(add.ColumnType) => add,

        // Only when the column is *becoming* the discouraged type — altering a column that already has
        // it (e.g. just changing nullability) is not a new decision to flag.
        AlterColumnOperation alter when provider.IsDiscouragedJsonColumnType(alter.ColumnType)
                                        && !provider.IsDiscouragedJsonColumnType(alter.OldColumn?.ColumnType) => alter,

        _ => null,
    };
}
