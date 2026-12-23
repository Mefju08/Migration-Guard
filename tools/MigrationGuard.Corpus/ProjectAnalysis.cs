using System.Diagnostics;
using System.Text.Json;

namespace MigrationGuard.Corpus;

/// <summary>
/// Analyzes the contexts of one project, each in a process of its own: a migration can end the process, and
/// assemblies that one context loaded must not help the next one.
/// </summary>
internal static class ProjectAnalysis
{
    public const string ContextCommand = "context";

    public static ProjectResult Run(string repository, IEnumerable<(string Assembly, string Context, string Engine)> contexts) =>
        new(ProjectResult.CurrentVersion, [.. contexts.Select(c => Run(repository, c.Assembly, c.Context, c.Engine))]);

    private static ContextResult Run(string repository, string assembly, string context, string engine)
    {
        string scratch = Directory.CreateTempSubdirectory("corpus-").FullName;
        try
        {
            string output = Path.Combine(scratch, "result.json");
            string runner = typeof(ProjectAnalysis).Assembly.Location;
            // How the tool starts itself for an assembly that needs ASP.NET Core. Here it is always so, because only the
            // released tool decides whether it can read the assembly; its findings are compared with those of this process.
            string runtimeConfig = Path.Combine(AppContext.BaseDirectory, "MigrationGuard.Tool.aspnetcore.runtimeconfig.json");
            using Process process = Process.Start(
                Environment.ProcessPath!,
                ["exec", "--roll-forward", "LatestMajor", "--runtimeconfig", runtimeConfig,
                    runner, ContextCommand, repository, output, assembly, context, engine]);
            process.WaitForExit();
            // A migration can also end the process with the exit code of a success.
            return process.ExitCode == 0 && File.Exists(output)
                ? JsonSerializer.Deserialize<ContextResult>(File.ReadAllText(output), CorpusJson.Options)!
                : new ContextResult(
                    context, engine, null, null,
                    [$"the analysis ended with exit code {process.ExitCode}"], [], [],
                    [.. RunConfiguration.Of(engine).Select(run => new RunResult(run.Edition, run.LargeTables, []))],
                    ReleaseResult.None);
        }
        finally
        {
            Directory.Delete(scratch, recursive: true);
        }
    }
}
