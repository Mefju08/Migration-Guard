using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace MigrationGuard.Core;

/// <summary>
/// MC0016 — adding a column whose type the provider's own documentation discourages (PostgreSQL's
/// <c>json</c>, for which the docs recommend <c>jsonb</c> for most applications). Provider-aware.
/// Default severity: Warning — this encodes only the documented recommendation, not an unverified
/// claim about query behavior (see docs/rules/MC0016.md).
/// </summary>
public sealed class JsonColumnRule : IMigrationRule
{
    public string Id => RuleIds.MC0016;

    public IEnumerable<Diagnostic> Analyze(MigrationInfo migration, AnalysisContext ctx)
    {
        foreach (MigrationOperation op in migration.UpOperations)
        {
            if (op is AddColumnOperation add && ctx.Provider.IsDiscouragedJsonColumnType(add.ColumnType))
            {
                yield return new Diagnostic(
                    Id,
                    Severity.Warning,
                    migration.Id,
                    $"Adds column \"{add.Name}\" to \"{add.Table}\" with type \"{add.ColumnType}\". {ctx.Provider.DisplayName} documentation recommends jsonb for most applications.",
                    ctx.Provider.JsonColumnSafeAlternative,
                    RuleDocs.Link(Id));
            }
        }
    }
}
