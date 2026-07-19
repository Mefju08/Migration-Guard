using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace MigrationGuard.Core;

/// <summary>
/// MC0003 — creating an index. A plain CREATE INDEX built by EF Core runs inside the migration
/// transaction and locks out writes while the index is built. Provider-aware: fires only when the
/// provider profile reports that index creation blocks writes (so unknown providers stay silent).
/// EF's model has no "concurrent" index (CONCURRENTLY cannot run in a transaction), so every
/// <see cref="CreateIndexOperation"/> is a blocking build. Default severity: Error. An index on a table
/// created in the same migration is not flagged — the table is brand-new and empty, so there is no
/// existing traffic to block (the same reason MC0006/MC0012 ignore constraints inside a CreateTable).
/// </summary>
internal sealed class CreateIndexRule : IMigrationRule
{
    public string Id => RuleIds.MC0003;

    public IEnumerable<Diagnostic> Analyze(MigrationInfo migration, AnalysisContext ctx)
    {
        if (!ctx.Provider.IndexCreationBlocksWrites)
            yield break;

        var newTables = migration.UpOperations
            .OfType<CreateTableOperation>()
            .Select(t => t.Name)
            .ToHashSet(StringComparer.Ordinal);

        foreach (MigrationOperation op in migration.UpOperations)
        {
            if (op is CreateIndexOperation index && !newTables.Contains(index.Table))
            {
                yield return new Diagnostic(
                    Id,
                    ctx.Provider.IndexCreationSeverity,
                    migration.Id,
                    $"Creates index \"{index.Name}\" on \"{index.Table}\". On {ctx.Provider.DisplayName} a plain index build holds table locks for the duration of the build.",
                    ctx.Provider.ConcurrentIndexSafeAlternative,
                    RuleDocs.Link(Id));
            }
        }
    }
}
