using System.Globalization;
using System.Text.Json;

namespace MigrationGuard.Corpus;

/// <summary>The runner of the corpus of public projects (corpus/README.md). corpus/run/project.sh starts it.</summary>
internal static class Program
{
    private const string Usage = """
        In the sandbox:
          analyze <repository> <result.json> (<assembly> <DbContext> <provider>)...

        Outside of it, on results of code we do not trust:
          check <manifest.json> <project> <result.json> <checked.json>     writes the result again when it is valid
          summary <manifest.json> <directory with results> <project>...  prints Markdown
          analyzed <manifest.json> <directory with results> <project>    exit code 0 when every DbContext was analyzed
          report <manifest.json> <directory with results> <directory with verdicts>
                                                                         prints Markdown when every shape has a verdict
          sample <manifest.json> <directory with results> <directory with verdicts> <size> <seed>
                                                                         prints random verdicts for a person to check
        """;

    private static int Main(string[] args)
    {
        try
        {
            switch (args)
            {
                case ["analyze", var repository, var output, .. { Length: > 0 } contexts] when contexts.Length % 3 == 0:
                    Write(output, ProjectAnalysis.Run(repository, contexts.Chunk(3).Select(c => (c[0], c[1], c[2]))));
                    return 0;

                case [ProjectAnalysis.ContextCommand, var repository, var output, var assembly, var context, var engine]:
                    Write(output, ContextAnalysis.Run(assembly, context, engine, repository));
                    return 0;

                case ["check", var manifest, var project, var result, var output]:
                    Write(output, ResultCheck.Read(ResultCheck.ReadFile(result), Manifest.Load(manifest).Find(project)));
                    return 0;

                case ["summary", var manifest, var directory, .. { Length: > 0 } projects]:
                    Console.Write(RunSummary.Render(Manifest.Load(manifest), directory, projects));
                    return 0;

                case ["analyzed", var manifest, var directory, var project]:
                    return RunSummary.IsAnalyzed(Manifest.Load(manifest), directory, project) ? 0 : 1;

                case ["report", var manifest, var directory, var verdicts]:
                    Console.Write(CorpusReport.Render(Manifest.Load(manifest), directory, Verdicts.Load(verdicts)));
                    return 0;

                case ["sample", var manifest, var directory, var verdicts, var size, var seed]
                    when int.TryParse(size, NumberStyles.None, CultureInfo.InvariantCulture, out int count)
                    && int.TryParse(seed, NumberStyles.None, CultureInfo.InvariantCulture, out int number):
                    Console.Write(CorpusReport.RenderSample(Manifest.Load(manifest), directory, Verdicts.Load(verdicts), count, number));
                    return 0;

                default:
                    Console.Error.WriteLine(Usage);
                    return 2;
            }
        }
        catch (FormatException ex)
        {
            Console.Error.WriteLine($"corpus: {ex.Message}");
            return 1;
        }
    }

    private static void Write<T>(string path, T value) =>
        File.WriteAllText(path, JsonSerializer.Serialize(value, CorpusJson.Options));
}
