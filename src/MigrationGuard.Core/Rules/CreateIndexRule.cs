using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace MigrationGuard.Core;

/// <summary>
/// MC0003 — creating an index. A plain CREATE INDEX built by EF Core runs inside the migration
/// transaction and locks out writes while the index is built. Provider-aware: fires only when the
/// provider profile reports that index creation blocks writes (so unknown providers stay silent).
/// EF Core itself has no "concurrent" index, but the providers express one as an annotation on the
/// operation (<see cref="ProviderProfile.NonBlockingIndexAnnotation"/>); when it is <c>true</c>, the
/// provider generates the non-blocking build and the rule stays silent. Default severity: Error.
/// </summary>
internal sealed class CreateIndexRule : IMigrationRule
{
    public string Id => RuleIds.MC0003;

    public IEnumerable<Diagnostic> Analyze(MigrationInfo migration, AnalysisContext ctx)
    {
        if (!ctx.Provider.IndexCreationBlocksWrites)
            yield break;

        foreach (MigrationOperation op in Ops.OnExistingTables(migration.UpOperations))
        {
            if (op is CreateIndexOperation index
                && !Ops.HasTrueAnnotation(index, ctx.Provider.NonBlockingIndexAnnotation))
            {
                yield return new Diagnostic(
                    Id,
                    ctx.Provider.IndexCreationSeverity,
                    migration.Id,
                    $"Creates index \"{index.Name}\" on \"{index.Table}\". On {ctx.Provider.DisplayName} a plain index build holds table locks for the duration of the build.",
                    ctx.Provider.ConcurrentIndexSafeAlternative,
                    RuleDocs.Link(Id),
                    migration.LocationOf(op));
            }
        }
    }
}
