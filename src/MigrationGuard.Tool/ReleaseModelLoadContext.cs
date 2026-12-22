using System.Reflection;
using System.Runtime.Loader;
using System.Text.Json;
using MigrationGuard.Core.Release;

namespace MigrationGuard.Tool;

/// <summary>
/// Reads the models of migrations with the EF Core that belongs to the target. <see cref="MigrationsLoadContext"/>
/// gives the target the EF Core of the tool, which can run <c>Up</c> but cannot build a model that a later version
/// scaffolded. Here MigrationGuard.Core is loaded once more, next to the target's EF Core, and only JSON leaves the
/// context, because its types are not the host's (ADR-002).
/// </summary>
internal sealed class ReleaseModelLoadContext(MigrationsLoadContext target)
    : AssemblyLoadContext("MigrationGuard.ReleaseModelLoadContext", isCollectible: false)
{
    private const string EntityFrameworkCore = "Microsoft.EntityFrameworkCore";

    private static readonly string ReaderAssemblyPath = typeof(MigrationModelReader).Assembly.Location;

    /// <param name="migrationTypeName">Full name of a migration in the target assembly.</param>
    public IReadOnlyList<ModelTable> Read(string migrationTypeName)
    {
        Type migration = LoadFromAssemblyPath(target.TargetAssemblyPath).GetType(migrationTypeName, throwOnError: true)!;
        MethodInfo read = LoadFromAssemblyPath(ReaderAssemblyPath)
            .GetType(typeof(MigrationModelReader).FullName!, throwOnError: true)!
            .GetMethod(nameof(MigrationModelReader.ReadAsJson))!;
        string json = read.CreateDelegate<Func<Type, string>>()(migration);
        return JsonSerializer.Deserialize<ModelTable[]>(json)!;
    }

    protected override Assembly? Load(AssemblyName assemblyName)
    {
        // Core of the tool, and not a copy the target may have through MigrationGuard.Testing.
        if (assemblyName.Name == typeof(MigrationModelReader).Assembly.GetName().Name)
            return LoadFromAssemblyPath(ReaderAssemblyPath);

        if (target.FindFile(assemblyName) is { } path)
            return LoadFromAssemblyPath(path);

        // Returning null would fall back to the EF Core of the tool.
        if (assemblyName.Name?.StartsWith(EntityFrameworkCore, StringComparison.OrdinalIgnoreCase) == true)
            throw new FileNotFoundException($"{assemblyName.Name} is not next to '{target.TargetAssemblyPath}'.");

        return null;
    }
}
