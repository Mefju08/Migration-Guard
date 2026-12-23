using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace MigrationGuard.Core;

/// <summary>
/// MC0006 — adding a foreign key to an existing table. Validating existing rows takes a lock that blocks writes for as
/// long as it reads them (SHARE ROW EXCLUSIVE on PostgreSQL). Provider-aware. Default severity: Error.
/// A foreign key of a new table has no rows to validate. It locks the existing parent for a moment, and no database has a
/// lighter way, so that is left to MC0008. When raw SQL can have filled the new table, its rows are validated: Warning.
/// </summary>
internal sealed class AddForeignKeyRule : IMigrationRule
{
    public string Id => RuleIds.MC0006;

    public IEnumerable<Diagnostic> Analyze(MigrationInfo migration, AnalysisContext ctx)
    {
        if (!ctx.Provider.AddForeignKeyValidatesUnderLock)
            yield break;

        foreach ((MigrationOperation op, bool onExistingTable, _) in Ops.WithExistingTables(migration.UpOperations))
        {
            if (op is not AddForeignKeyOperation fk || !(onExistingTable || IsFilledBySql(fk, migration)))
                continue;

            yield return new Diagnostic(
                Id,
                onExistingTable ? Severity.Error : Severity.Warning,
                migration.Id,
                $"Adds foreign key \"{fk.Name}\" on \"{fk.Table}\". {ctx.Provider.AddForeignKeyRisk}",
                ctx.Provider.AddForeignKeySafeAlternative,
                RuleDocs.Link(Id),
                migration.LocationOf(op));
        }
    }

    private static bool IsFilledBySql(AddForeignKeyOperation key, MigrationInfo migration)
    {
        (string? Schema, string Name) table = (key.Schema, key.Table);
        foreach (MigrationOperation op in migration.UpOperations.TakeWhile(op => !ReferenceEquals(op, key)).Reverse())
        {
            if (op is SqlOperation sql && Ops.MentionsName(sql.Sql, table.Name))
                return true;
            if (op is RenameTableOperation rename && Ops.NewNameOf(rename) == table)
                table = (rename.Schema, rename.Name);
        }

        return false;
    }
}
