using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace MigrationGuard.Core;

/// <summary>
/// MC0001 — dropping a column or table. During a rolling deploy the previous app version is still
/// running and still references the dropped object. Provider-agnostic. Default severity: Error; what a known
/// release says about the object can lower it (<see cref="ReleaseFinding"/>).
/// </summary>
internal sealed class DropColumnOrTableRule : IMigrationRule
{
    // Measured on PostgreSQL, MySQL and SQL Server, as two releases (docs/evidence/rolling-deployment.md).
    private const string ColumnAdvice =
        "Expand → migrate → contract, in two releases. (1) Remove the property and add a migration. Delete only DropColumn from " +
        "it; if the column is NOT NULL and has no default in the database, put AlterColumn with defaultValue in its place, " +
        "otherwise the new version cannot insert rows. (2) Deploy it everywhere. (3) In the next release add an empty migration " +
        "and write DropColumn in it.";

    public string Id => RuleIds.MC0001;

    public IEnumerable<Diagnostic> Analyze(MigrationInfo migration, AnalysisContext ctx)
    {
        foreach (MigrationOperation op in migration.UpOperations)
        {
            switch (op)
            {
                case DropColumnOperation drop:
                    yield return ReleaseFinding.Create(
                        Id, migration, op, ctx,
                        $"Drops column \"{drop.Name}\" from \"{drop.Table}\".",
                        "During a rolling deploy, old app instances still read/write this column.",
                        ColumnAdvice,
                        " If no code of the release uses the column and only its model still has it, that first step is all that is missing.");
                    break;

                case DropTableOperation dropTable:
                    yield return ReleaseFinding.Create(
                        Id, migration, op, ctx,
                        $"Drops table \"{dropTable.Name}\".",
                        "During a rolling deploy, old app instances still reference this table.",
                        "Expand → migrate → contract: stop using the table and deploy first, then drop it in a later migration.",
                        " If no code of the release uses the table and only its model still has it, remove the entity, delete DropTable " +
                        "from the generated migration, and deploy that first.");
                    break;
            }
        }
    }
}
