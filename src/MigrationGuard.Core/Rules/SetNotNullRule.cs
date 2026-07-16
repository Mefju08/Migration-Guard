using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace MigrationGuard.Core;

/// <summary>
/// MC0004 — making an existing column NOT NULL. On PostgreSQL this scans the whole table under an
/// ACCESS EXCLUSIVE lock unless a valid CHECK already proves no NULL exists. Provider-aware (fires
/// only where <see cref="ProviderProfile.SetNotNullScansTable"/> is set). Default severity: Error.
/// </summary>
public sealed class SetNotNullRule : IMigrationRule
{
    public string Id => RuleIds.MC0004;

    public IEnumerable<Diagnostic> Analyze(MigrationInfo migration, AnalysisContext ctx)
    {
        if (!ctx.Provider.SetNotNullScansTable)
            yield break;

        foreach (MigrationOperation op in migration.UpOperations)
        {
            if (op is AlterColumnOperation alter && alter is { IsNullable: false, OldColumn.IsNullable: true })
            {
                yield return new Diagnostic(
                    Id,
                    Severity.Error,
                    migration.Id,
                    $"Makes column \"{alter.Name}\" on \"{alter.Table}\" NOT NULL. On {ctx.Provider.DisplayName} this scans the whole table under an ACCESS EXCLUSIVE lock.",
                    ctx.Provider.SetNotNullSafeAlternative,
                    RuleDocs.Link(Id));
            }
        }
    }
}
