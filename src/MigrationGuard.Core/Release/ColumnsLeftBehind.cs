using System.Reflection;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace MigrationGuard.Core.Release;

/// <summary>Required columns that a new version stops mapping while they stay in the database (MC0019).</summary>
/// <param name="Notes">What could not be judged, for the report.</param>
internal sealed record ColumnsLeftBehind(IReadOnlyList<ColumnLeftBehind> Columns, IReadOnlyList<string> Notes)
{
    /// <param name="migrationTypes">All migrations of the context.</param>
    /// <param name="loaded">The same, read with <paramref name="releasedIds"/> as released.</param>
    /// <param name="baseline">Ids that are skipped.</param>
    /// <param name="releasedIds">Ids that the release has; null when there is none to compare with.</param>
    /// <param name="readModel">Reads the model of a migration or of the snapshot with the EF Core that scaffolded it.</param>
    /// <returns>Null when the rule is turned off.</returns>
    public static ColumnsLeftBehind? Find(
        MigrationGuardConfiguration config,
        Type contextType,
        Assembly migrationsAssembly,
        IReadOnlyList<Type> migrationTypes,
        LoadedMigrations loaded,
        IReadOnlySet<string> baseline,
        IReadOnlySet<string>? releasedIds,
        Func<Type, IReadOnlyList<ModelTable>> readModel)
    {
        if (config.IsDisabled(RuleIds.MC0019))
            return null;

        Dictionary<string, Type> types = migrationTypes
            .DistinctBy(MigrationLoader.MigrationIdOf)
            .ToDictionary(MigrationLoader.MigrationIdOf, StringComparer.Ordinal);
        MigrationInfo[] judged =
        [
            .. loaded.Migrations.Where(migration => !baseline.Contains(migration.Id) && releasedIds?.Contains(migration.Id) != true),
        ];
        return new LeftBehindFinder(
            config.Provider,
            types.Keys,
            judged,
            () => readModel(FindSnapshot(migrationsAssembly, contextType)),
            id => readModel(types[id]),
            id => MigrationLoader.Read(types[id], config.Provider.ActiveProvider)).Find();
    }

    private static Type FindSnapshot(Assembly assembly, Type contextType) =>
        assembly.GetTypes().FirstOrDefault(type =>
            !type.IsAbstract
            && typeof(ModelSnapshot).IsAssignableFrom(type)
            && type.GetCustomAttribute<DbContextAttribute>()?.ContextType == contextType)
        ?? throw new InvalidOperationException("the migrations assembly does not have it");
}

/// <param name="MigrationId">The migration whose model no longer has the column.</param>
/// <param name="Table">The name in the last model that has it.</param>
/// <param name="Column">The same.</param>
/// <param name="MadeNullableBy">The operation because of which the column takes <c>NULL</c>; null when it is
/// <c>NOT NULL</c>.</param>
internal sealed record ColumnLeftBehind(string MigrationId, string Table, string Column, MigrationOperation? MadeNullableBy);
