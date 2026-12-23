using System.Reflection;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using MigrationGuard.Core.Release;

namespace MigrationGuard.Core;

/// <summary>
/// Turns compiled <c>Migration</c> types into <see cref="MigrationInfo"/> using the semantic model
/// (ADR-001): instantiate, set <c>ActiveProvider</c>, run <c>Up</c> noting where each operation comes from
/// (ADR-005), read the down operations. Shared by the Testing package and the Tool; neither needs a database.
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
        ArgumentNullException.ThrowIfNull(activeProvider);

        return DiscoverMigrationTypes(assembly, contextType)
            .Select(type => Read(type, activeProvider))
            .OrderBy(m => m.Id, StringComparer.Ordinal)
            .ToArray();
    }

    /// <summary>
    /// Finds the (unordered) migration types for <paramref name="contextType"/> without instantiating
    /// them — lets the Tool read each one defensively (ADR-002) instead of failing the whole batch.
    /// </summary>
    public static IReadOnlyList<Type> DiscoverMigrationTypes(Assembly assembly, Type contextType)
    {
        ArgumentNullException.ThrowIfNull(assembly);
        ArgumentNullException.ThrowIfNull(contextType);

        var types = new List<Type>();
        foreach (Type type in assembly.GetTypes())
        {
            if (type.IsAbstract || !typeof(Migration).IsAssignableFrom(type))
                continue;

            DbContextAttribute? dbContext = type.GetCustomAttribute<DbContextAttribute>();
            if (dbContext is not null && dbContext.ContextType != contextType)
                continue;

            types.Add(type);
        }

        return types;
    }

    /// <summary>
    /// Migration ids for the context, ordered — read from the <c>[Migration]</c> attribute without
    /// instantiating anything, so it works even when a migration's dependencies cannot be resolved.
    /// Used to generate baseline files.
    /// </summary>
    public static IReadOnlyList<string> DiscoverMigrationIds(Assembly assembly, Type contextType) =>
        DiscoverMigrationTypes(assembly, contextType)
            .Select(MigrationIdOf)
            .OrderBy(id => id, StringComparer.Ordinal)
            .ToArray();

    /// <summary>
    /// The migration id of a type, read from its <c>[Migration]</c> attribute (falling back to the type
    /// name) — WITHOUT instantiating it. Lets callers check the baseline first, so a baselined migration whose
    /// dependencies cannot be resolved never fails the run.
    /// </summary>
    public static string MigrationIdOf(Type migrationType)
    {
        ArgumentNullException.ThrowIfNull(migrationType);
        return migrationType.GetCustomAttribute<MigrationAttribute>()?.Id ?? migrationType.Name;
    }

    /// <summary>Instantiates one migration and reads its operation model via <paramref name="activeProvider"/>.</summary>
    public static MigrationInfo Read(Type migrationType, string activeProvider) =>
        Read(migrationType, activeProvider, MigrationModelReader.Read);

    /// <param name="readModel">Reads the model of a migration with the EF Core it was scaffolded with. Called only when a
    /// rule needs what the operations do not say.</param>
    internal static MigrationInfo Read(
        Type migrationType, string activeProvider, Func<Type, IReadOnlyList<ModelTable>> readModel)
    {
        ArgumentNullException.ThrowIfNull(migrationType);
        ArgumentNullException.ThrowIfNull(activeProvider);

        Migration migration = Instantiate(migrationType, activeProvider);
        (IReadOnlyList<MigrationOperation> upOperations, IReadOnlyDictionary<MigrationOperation, SourceLocation> locations) =
            UpMethod.Run(migration);

        // A provider package's assembly is named after its ActiveProvider string.
        AssemblyName[] references = migrationType.Assembly.GetReferencedAssemblies();
        return new MigrationInfo(
            MigrationIdOf(migrationType),
            upOperations,
            ReadDownOperations(migration),
            SafeToRunReader.Read(migrationType),
            ReferencedVersion(references, activeProvider),
            UpMethod.FirstLine(migrationType),
            locations,
            EfCoreVersionOf(references))
        {
            ReadTargetModel = () => readModel(migrationType),
        };
    }

    /// <summary>
    /// Reads a migration that is not judged, only for what it says about the columns that a later one changes. One that
    /// cannot be read has no operations, which makes the history before it unknown: skipping a migration never fails
    /// the run (ADR-002).
    /// </summary>
    public static MigrationInfo ReadSkipped(Type migrationType, string activeProvider)
    {
        ArgumentNullException.ThrowIfNull(migrationType);
        ArgumentNullException.ThrowIfNull(activeProvider);

        try
        {
            return ReadHistory(migrationType, activeProvider, MigrationModelReader.Read);
        }
        catch (Exception)
        {
            return new MigrationInfo(MigrationIdOf(migrationType), [], []);
        }
    }

    /// <summary>Only what <c>Up</c> does. Throws when the migration cannot be read.</summary>
    /// <param name="readModel">As for <see cref="Read(Type, string, Func{Type, IReadOnlyList{ModelTable}})"/>.</param>
    internal static MigrationInfo ReadHistory(
        Type migrationType, string activeProvider, Func<Type, IReadOnlyList<ModelTable>> readModel) =>
        new(
            MigrationIdOf(migrationType),
            Instantiate(migrationType, activeProvider).UpOperations,
            [],
            // One that the release does not have can share the transaction of a judged one.
            efCoreVersion: EfCoreVersionOf(migrationType.Assembly.GetReferencedAssemblies()))
        {
            ReadTargetModel = () => readModel(migrationType),
        };

    private static Migration Instantiate(Type migrationType, string activeProvider)
    {
        var migration = (Migration)Activator.CreateInstance(migrationType)!;
        migration.ActiveProvider = activeProvider;
        return migration;
    }

    /// <summary>
    /// The <c>Down</c> operations, or none when the migration declares itself irreversible: the base
    /// <c>Migration.Down</c> throws <see cref="NotSupportedException"/> when it is not overridden, and an exception
    /// that the migration throws by hand says the same. Any other exception means the migration could not be read
    /// and must surface (ADR-002).
    /// </summary>
    private static IReadOnlyList<MigrationOperation> ReadDownOperations(Migration migration)
    {
        try
        {
            return migration.DownOperations;
        }
        catch (Exception ex) when (ex is NotSupportedException or NotImplementedException || IsThrownBy(migration, ex))
        {
            return [];
        }
    }

    /// <summary>
    /// True when the code of the user threw the exception, and not a library it called. A type, member or assembly that
    /// cannot be loaded is left out, because the runtime reports it from the method that needed it.
    /// </summary>
    private static bool IsThrownBy(Migration migration, Exception ex) =>
        ex is not (TypeLoadException or MissingMemberException or IOException or BadImageFormatException or TypeInitializationException)
        && ex.TargetSite?.Module.Assembly == migration.GetType().Assembly;

    private static Version? EfCoreVersionOf(AssemblyName[] references) =>
        ReferencedVersion(references, "Microsoft.EntityFrameworkCore.Relational");

    private static Version? ReferencedVersion(AssemblyName[] references, string name) =>
        references
            .FirstOrDefault(reference => string.Equals(reference.Name, name, StringComparison.OrdinalIgnoreCase))
            ?.Version;
}
