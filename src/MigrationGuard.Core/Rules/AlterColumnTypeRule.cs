using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace MigrationGuard.Core;

/// <summary>
/// MC0005 — changing a column's type. This rewrites the whole table (under ACCESS EXCLUSIVE on
/// PostgreSQL) except for binary-coercible changes the provider profile recognizes as no-rewrite
/// (e.g. widening a varchar). Provider-aware. A column type the migration does not name is the default one of the
/// provider. Default severity: Error, or Warning when the rewrite depends on something the migration does not show.
/// </summary>
internal sealed class AlterColumnTypeRule : IMigrationRule
{
    public string Id => RuleIds.MC0005;

    public IEnumerable<Diagnostic> Analyze(MigrationInfo migration, AnalysisContext ctx)
    {
        if (!ctx.Provider.AnalyzesColumnTypeChange)
            yield break;

        foreach (MigrationOperation op in Ops.OnExistingTables(migration.UpOperations))
        {
            if (op is not AlterColumnOperation alter || alter.OldColumn is null)
                continue;

            (RewriteRisk rewrites, string reason) = Assess(alter, migration, ctx);
            if (rewrites == RewriteRisk.None)
                continue;

            yield return new Diagnostic(
                Id,
                rewrites == RewriteRisk.Certain ? Severity.Error : Severity.Warning,
                migration.Id,
                $"Changes the type of column \"{alter.Name}\" on \"{alter.Table}\". {reason}",
                ctx.Provider.ColumnTypeChangeSafeAlternative,
                RuleDocs.Link(Id),
                migration.LocationOf(op));
        }
    }

    /// <summary>What the operation does to the type of the column, and to the table because of it.</summary>
    public static (RewriteRisk Rewrites, string Reason) Assess(AlterColumnOperation alter, MigrationInfo migration, AnalysisContext ctx)
    {
        ProviderProfile provider = ctx.Provider;
        ColumnDefinition? before = ctx.ColumnBefore(migration, alter);
        ColumnOperation old = before?.Column ?? alter.OldColumn;
        string? oldNamed = before is null ? old.ColumnType : ColumnHistory.NamedTypeOf(before);
        if (oldNamed is null && provider.DefaultColumnType(old) is null)
            oldNamed = alter.OldColumn.ColumnType; // the earlier migrations do not tell
        string? newNamed = ColumnHistory.NamedTypeOf(new ColumnDefinition(alter, migration));
        string? oldType = oldNamed ?? provider.DefaultColumnType(old);
        string? newType = newNamed ?? provider.DefaultColumnType(alter);
        bool oneIsNamed = (oldNamed is null) != (newNamed is null);
        bool known = oldType is not null && newType is not null
            && !(oneIsNamed && NamesCharacterSet(oldNamed ?? newNamed));

        // With both types the CLR type does not matter: an int that becomes an enum stays an int column.
        bool sameType = known
            ? string.Equals(oldType, newType, StringComparison.OrdinalIgnoreCase)
            : alter.ClrType == old.ClrType;
        if (!sameType)
        {
            RewriteRisk rewrites = provider.ColumnTypeChangeRewrites(oldType, newType);
            return (rewrites, provider.ColumnTypeChangeRisk(rewrites));
        }

        return known || !oneIsNamed
            ? (RewriteRisk.None, string.Empty)
            : (RewriteRisk.Possible,
                "The migration does not name the column type both before and after the change, so this may rewrite " +
                "the whole table under a heavy lock. Check the SQL of the migration (dotnet ef migrations script).");
    }

    /// <summary>On MySQL a type can carry them, as in <c>varchar(100) CHARACTER SET utf8mb4</c>. A default type never
    /// does, so comparing the two cannot tell whether they change.</summary>
    private static bool NamesCharacterSet(string? type) =>
        Ops.Mentions(type, " CHARACTER SET ") || Ops.Mentions(type, " COLLATE ");
}
