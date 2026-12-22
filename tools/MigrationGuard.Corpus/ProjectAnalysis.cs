using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;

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
        // First exactly what the released tool does.
        ContextResult released = Start(repository, assembly, context, engine, withAspNetCore: false);
        if (released.Errors.Count == 0)
            return released;

        ContextResult withAspNetCore = Start(repository, assembly, context, engine, withAspNetCore: true);
        ContextResult better = withAspNetCore.Migrations.Count > released.Migrations.Count
            ? withAspNetCore with { NeedsAspNetCore = true }
            : released with { Errors = [.. released.Errors.Union(withAspNetCore.Errors)] };
        return better with { Errors = [.. better.Errors.Take(ResultCheck.MaxErrors)] };
    }

    private static ContextResult Start(string repository, string assembly, string context, string engine, bool withAspNetCore)
    {
        string scratch = Directory.CreateTempSubdirectory("corpus-").FullName;
        try
        {
            string output = Path.Combine(scratch, "result.json");
            string runner = typeof(ProjectAnalysis).Assembly.Location;
            string runtimeConfig = Path.ChangeExtension(runner, ".runtimeconfig.json");
            if (withAspNetCore)
                runtimeConfig = AddAspNetCore(runtimeConfig, scratch);

            using Process process = Process.Start(
                Environment.ProcessPath!,
                ["exec", "--runtimeconfig", runtimeConfig, runner, ContextCommand, repository, output, assembly, context, engine]);
            process.WaitForExit();
            // A migration can also end the process with the exit code of a success.
            return process.ExitCode == 0 && File.Exists(output)
                ? JsonSerializer.Deserialize<ContextResult>(File.ReadAllText(output), CorpusJson.Options)!
                : new ContextResult(
                    context, engine, null, null, false,
                    [$"the analysis ended with exit code {process.ExitCode}"], [], [], [], []);
        }
        finally
        {
            Directory.Delete(scratch, recursive: true);
        }
    }

    /// <summary>
    /// The tool runs on Microsoft.NETCore.App alone, so an assembly with any type that needs ASP.NET Core stops it.
    /// This is what a reference to the ASP.NET Core runtime would change: the host also takes the newer version of an
    /// assembly that both the runtime and the tool have.
    /// </summary>
    private static string AddAspNetCore(string runtimeConfig, string directory)
    {
        JsonNode config = JsonNode.Parse(File.ReadAllText(runtimeConfig))!;
        JsonObject options = config["runtimeOptions"]!.AsObject();
        JsonNode framework = options["framework"]!;
        options.Remove("framework");
        JsonNode aspNetCore = framework.DeepClone();
        aspNetCore["name"] = "Microsoft.AspNetCore.App";
        options["frameworks"] = new JsonArray(framework, aspNetCore);

        string path = Path.Combine(directory, "aspnetcore.runtimeconfig.json");
        File.WriteAllText(path, config.ToJsonString());
        return path;
    }
}
