using System.Reflection;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace MigrationGuard.Core;

/// <summary>
/// Turns compiled <c>Migration</c> types into <see cref="MigrationInfo"/> using the semantic model
/// (ADR-001): instantiate, set <c>ActiveProvider</c>, read up/down operations. Shared by the Testing
/// package and the Tool; neither needs a database.
/// </summary>
public static class MigrationLoader
{
    /// <summary>
    /// Discovers the migrations for <paramref name="contextType"/> in <paramref name="assembly"/>,
    /// ordered by migration id. A migration is included when its <c>[DbContext]</c> attribute matches
    /// the context (or is absent).
    /// </summary>
    public static IReadOnlyList<MigrationInfo> Load(Assembly assembly, Type contextType, string activeProvider)
    {
        ArgumentNullException.ThrowIfNull(assembly);
        ArgumentNullException.ThrowIfNull(contextType);
        ArgumentNullException.ThrowIfNull(activeProvider);

        var migrations = new List<MigrationInfo>();

        foreach (Type type in assembly.GetTypes())
        {
            if (type.IsAbstract || !typeof(Migration).IsAssignableFrom(type))
                continue;

            DbContextAttribute? dbContext = type.GetCustomAttribute<DbContextAttribute>();
            if (dbContext is not null && dbContext.ContextType != contextType)
                continue;

            migrations.Add(Read(type, activeProvider));
        }

        return migrations
            .OrderBy(m => m.Id, StringComparer.Ordinal)
            .ToArray();
    }

    private static MigrationInfo Read(Type migrationType, string activeProvider)
    {
        var migration = (Migration)Activator.CreateInstance(migrationType)!;
        migration.ActiveProvider = activeProvider;

        string id = migrationType.GetCustomAttribute<MigrationAttribute>()?.Id ?? migrationType.Name;

        return new MigrationInfo(
            id,
            migration.UpOperations,
            migration.DownOperations,
            SafeToRunReader.Read(migrationType),
            migrationType);
    }
}
