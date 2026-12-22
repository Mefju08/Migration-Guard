using System.ComponentModel;
using System.Diagnostics;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Runtime.InteropServices;

namespace MigrationGuard.Tool;

/// <summary>
/// Runs the tool again with ASP.NET Core when the assembly needs it (ADR-002 § Assemblies that need ASP.NET Core).
/// The tool itself asks for the .NET runtime alone, so that it also works where nothing else is installed, and a
/// running process cannot add a framework.
/// </summary>
internal static class AspNetCoreRuntime
{
    // Read by the host instead of MigrationGuard.Tool.runtimeconfig.json; it names both frameworks.
    private const string RuntimeConfig = "MigrationGuard.Tool.aspnetcore.runtimeconfig.json";

    /// <summary>The exit code of the second run, or null when this process can do the analysis itself.</summary>
    public static int? Rerun(string? assemblyPath, string[] arguments)
    {
        string runtime = RuntimeEnvironment.GetRuntimeDirectory(); // <root>/shared/Microsoft.NETCore.App/<version>
        string root = Path.GetFullPath(Path.Combine(runtime, "..", "..", ".."));
        string dotnet = Path.Combine(root, OperatingSystem.IsWindows() ? "dotnet.exe" : "dotnet");
        string runtimeConfig = Path.Combine(AppContext.BaseDirectory, RuntimeConfig);
        if (!File.Exists(assemblyPath) || !File.Exists(runtimeConfig))
            return null;

        try
        {
            if (NewestVersionDirectory(Path.Combine(root, "shared", "Microsoft.AspNetCore.App")) is not { } framework
                || !IsNeededBy(assemblyPath, framework, (string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!))
                return null;
        }
        catch (Exception)
        {
            // For example a broken deps.json. The analysis reads the same files and reports the failure with exit 2.
            return null;
        }

        string tool = typeof(AspNetCoreRuntime).Assembly.Location;
        // On the command line LatestMajor also covers the .NET runtime that ASP.NET Core itself asks for. In the file it
        // would not, and an ASP.NET Core older than the .NET runtime could not start.
        string[] host = ["exec", "--roll-forward", "LatestMajor", "--runtimeconfig", runtimeConfig];
        var startInfo = new ProcessStartInfo(dotnet, [.. host, tool, .. arguments])
        {
            UseShellExecute = false,
        };
        Process process;
        try
        {
            process = Process.Start(startInfo)!;
        }
        catch (Win32Exception)
        {
            return null; // the analysis here names what is missing
        }

        using (process)
        {
            process.WaitForExit();
            // Anything else is an error of the host or a crash, which has to stay a tool failure (SPEC §4).
            return process.ExitCode is 0 or 1 ? process.ExitCode : 2;
        }
    }

    /// <summary>
    /// Follows the references of the assembly through the files next to it, without loading anything. True when one of
    /// them is missing here, or is older here than the reference asks for, and the framework has it.
    /// </summary>
    /// <param name="trustedAssemblies">The files this process loads by name, as the host lists them.</param>
    internal static bool IsNeededBy(string assemblyPath, string frameworkDirectory, string trustedAssemblies)
    {
        var own = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (string file in trustedAssemblies.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            own.TryAdd(Path.GetFileNameWithoutExtension(file), file); // .NET 8 and 10 list System.Private.CoreLib twice
        // The second run. It must never start a third one, not even for an ASP.NET Core newer than the installed one.
        if (own.ContainsKey("Microsoft.AspNetCore"))
            return false;

        string fullPath = Path.GetFullPath(assemblyPath);
        var target = new MigrationsLoadContext(fullPath);
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { fullPath };
        var pending = new Queue<string>(visited);
        while (pending.TryDequeue(out string? path))
        {
            foreach (AssemblyName reference in ReferencesOf(path))
            {
                string name = reference.Name!;
                if (MigrationsLoadContext.UnifiedWithHost.Contains(name))
                    continue;

                if (target.FindFile(reference) is { } next)
                {
                    if (visited.Add(next))
                        pending.Enqueue(next);
                }
                else if (File.Exists(Path.Combine(frameworkDirectory, name + ".dll"))
                    && !(own.TryGetValue(name, out string? ownPath) && AssemblyName.GetAssemblyName(ownPath).Version >= reference.Version))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static AssemblyName[] ReferencesOf(string path)
    {
        try
        {
            using var file = new PEReader(File.OpenRead(path));
            if (!file.HasMetadata)
                return [];
            MetadataReader metadata = file.GetMetadataReader();
            return [.. metadata.AssemblyReferences.Select(handle => metadata.GetAssemblyReference(handle).GetAssemblyName())];
        }
        catch (Exception ex) when (ex is BadImageFormatException or IOException or UnauthorizedAccessException)
        {
            return []; // a native library, or a file the analysis may not need at all
        }
    }

    private static string? NewestVersionDirectory(string directory) => Directory.Exists(directory)
        ? Directory.GetDirectories(directory)
            .MaxBy(path => Version.TryParse(Path.GetFileName(path).Split('-')[0], out Version? version) ? version : new Version())
        : null;
}
