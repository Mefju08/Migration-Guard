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
            foreach (ColumnOperation column in DiscouragedColumns(op, ctx.Provider))
            {
                yield return new Diagnostic(
                    Id,
                    Severity.Warning,
                    migration.Id,
                    $"Column \"{column.Name}\" on \"{column.Table}\" uses type \"{column.ColumnType}\". {ctx.Provider.DisplayName} documentation recommends jsonb for most applications.",
                    ctx.Provider.JsonColumnSafeAlternative,
                    RuleDocs.Link(Id),
                    migration.LocationOf(op));
            }
        }
    }

    private static IEnumerable<ColumnOperation> DiscouragedColumns(MigrationOperation op, ProviderProfile provider)
    {
        switch (op)
        {
            case AddColumnOperation add when provider.IsDiscouragedJsonColumnType(add.ColumnType):
                yield return add;
                break;

            // Only when the column is *becoming* the discouraged type — altering a column that already
            // has it (e.g. just changing nullability) is not a new decision to flag.
            case AlterColumnOperation alter when provider.IsDiscouragedJsonColumnType(alter.ColumnType)
                                                 && !provider.IsDiscouragedJsonColumnType(alter.OldColumn?.ColumnType):
                yield return alter;
                break;

            // A discouraged column introduced by creating a new table — the most common way the type
            // enters a schema — is still a type-choice worth flagging (MC0016 is a design guideline).
            case CreateTableOperation create:
                foreach (AddColumnOperation column in create.Columns)
                    if (provider.IsDiscouragedJsonColumnType(column.ColumnType))
                        yield return column;
                break;
        }
    }
}
