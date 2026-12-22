using System.Reflection;
using System.Runtime.Loader;

namespace MigrationGuard.Tool;

/// <summary>
/// Loads the user's compiled migrations assembly and its private dependencies (e.g. the provider) in
/// isolation, while redirecting the EF Core contract assemblies and MigrationGuard's own contract
/// assemblies to the host's copy — version-agnostically. See ADR-002: unification is what makes the
/// migration operations (and <c>[SafeToRun]</c>) read back as the host's own types.
/// </summary>
internal sealed class MigrationsLoadContext : AssemblyLoadContext
{
    /// <summary>
    /// Assemblies redirected to the host's copy rather than loaded isolated — the EF Core contract
    /// assemblies plus MigrationGuard's own, so operations and <c>[SafeToRun]</c> read back as host
    /// types. Also used by <c>ToolRunner</c> to skip these when probing referenced assemblies for a
    /// split-layout DbContext.
    /// </summary>
    internal static readonly IReadOnlySet<string> UnifiedWithHost = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "Microsoft.EntityFrameworkCore",
        "Microsoft.EntityFrameworkCore.Relational",
        "Microsoft.EntityFrameworkCore.Abstractions",
        "MigrationGuard.Core",
        "MigrationGuard.Annotations",
    };

    private readonly AssemblyDependencyResolver _resolver;

    public MigrationsLoadContext(string targetAssemblyPath)
        : base("MigrationGuard.MigrationsLoadContext", isCollectible: false)
    {
        _resolver = new AssemblyDependencyResolver(targetAssemblyPath);
        TargetAssemblyPath = Path.GetFullPath(targetAssemblyPath);
    }

    internal string TargetAssemblyPath { get; }

    protected override Assembly? Load(AssemblyName assemblyName)
    {
        if (assemblyName.Name is not null && UnifiedWithHost.Contains(assemblyName.Name))
            return Default.LoadFromAssemblyName(new AssemblyName(assemblyName.Name));

        return FindFile(assemblyName) is { } path
            ? LoadFromAssemblyPath(path)
            : null; // BCL / shared framework -> Default context
    }

    /// <summary>The file that belongs to the target, or null when the target does not bring the assembly.</summary>
    internal string? FindFile(AssemblyName assemblyName)
    {
        string? path = _resolver.ResolveAssemblyToPath(assemblyName);
        if (path is not null)
            return path;

        // Fallback: probe next to the target assembly. Handles app-local dependencies whose deps.json
        // does not drive the resolver (e.g. a class library target, as in the fixtures).
        if (assemblyName.Name is not null)
        {
            string candidate = Path.Combine(Path.GetDirectoryName(TargetAssemblyPath)!, assemblyName.Name + ".dll");
            if (File.Exists(candidate))
                return candidate;
        }

        return null;
    }
}
