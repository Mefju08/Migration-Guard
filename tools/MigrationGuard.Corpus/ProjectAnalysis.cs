using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Loader;
using System.Text.Json;

namespace MigrationGuard.Corpus;

/// <summary>
/// Analyzes the contexts of one project, each in a process of its own: a migration can end the process, and
/// assemblies that one context loaded must not help the next one.
/// </summary>
internal static class ProjectAnalysis
{
    public const string ContextCommand = "context";
    public const string WithAspNetCore = "--with-aspnetcore";

    public static ProjectResult Run(string repository, IEnumerable<(string Assembly, string Context, string Engine)> contexts) =>
        new(ProjectResult.CurrentVersion, [.. contexts.Select(c => Run(repository, c.Assembly, c.Context, c.Engine))]);

    private static ContextResult Run(string repository, string assembly, string context, string engine)
    {
        // First exactly what the released tool does.
        ContextResult released = Start(repository, assembly, context, engine);
        if (released.Errors.Count == 0)
            return released;

        ContextResult withAspNetCore = Start(repository, assembly, context, engine, WithAspNetCore);
        return withAspNetCore.Migrations.Count > released.Migrations.Count
            ? withAspNetCore with { NeedsAspNetCore = true }
            : released;
    }

    private static ContextResult Start(string repository, string assembly, string context, string engine, params string[] options)
    {
        string output = Path.GetTempFileName();
        try
        {
            var start = new ProcessStartInfo(
                Environment.ProcessPath!,
                [typeof(ProjectAnalysis).Assembly.Location, ContextCommand, repository, output, assembly, context, engine, .. options]);
            using Process process = Process.Start(start)!;
            process.WaitForExit();
            return process.ExitCode == 0
                ? JsonSerializer.Deserialize<ContextResult>(File.ReadAllText(output), CorpusJson.Options)!
                : new ContextResult(
                    context, engine, null, null, false,
                    [$"the analysis ended with exit code {process.ExitCode}"], [], [], [], []);
        }
        finally
        {
            File.Delete(output);
        }
    }

    /// <summary>
    /// The tool runs on Microsoft.NETCore.App alone, so an assembly with any type that needs ASP.NET Core stops it.
    /// This adds the missing runtime for the assemblies that nothing else provides.
    /// </summary>
    public static void AddAspNetCore()
    {
        var runtime = new DirectoryInfo(RuntimeEnvironment.GetRuntimeDirectory()); // <root>/shared/Microsoft.NETCore.App/<version>
        string directory = Path.Combine(runtime.Parent!.Parent!.FullName, "Microsoft.AspNetCore.App", runtime.Name);
        AssemblyLoadContext.Default.Resolving += (loadContext, name) =>
        {
            string path = Path.Combine(directory, name.Name + ".dll");
            return File.Exists(path) ? loadContext.LoadFromAssemblyPath(path) : null;
        };
    }
}
