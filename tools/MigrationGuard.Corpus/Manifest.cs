using System.Text.Json;

namespace MigrationGuard.Corpus;

/// <summary>corpus/manifest.json: which projects are analyzed, at which commit and how.</summary>
/// <param name="Images">The SDK images by the version of .NET, pinned by digest.</param>
internal sealed record Manifest(IReadOnlyDictionary<string, string> Images, IReadOnlyList<CorpusProject> Projects)
{
    public static Manifest Load(string path) =>
        JsonSerializer.Deserialize<Manifest>(File.ReadAllText(path), CorpusJson.Options)
        ?? throw new FormatException($"{path} is empty");

    public CorpusProject Find(string name) =>
        Projects.SingleOrDefault(project => project.Name == name)
        ?? throw new ArgumentException($"not a project of the manifest: {name}");
}

/// <param name="Name">The repository on GitHub, <c>owner/name</c>.</param>
/// <param name="Status"><c>included</c>, <c>reserve</c> (runs only when named) or <c>excluded</c> (does not work;
/// <see cref="Note"/> says why).</param>
/// <param name="Sdk">A key of <see cref="Manifest.Images"/>.</param>
/// <param name="Hosts">What a restore may reach besides api.nuget.org, with the reason.</param>
internal sealed record CorpusProject(
    string Name,
    string Commit,
    string License,
    string Status,
    string? Note,
    string Sdk,
    IReadOnlyDictionary<string, string> Hosts,
    IReadOnlyList<CorpusTarget> Targets)
{
    /// <summary>The name as one part of a path.</summary>
    public string DirectoryName => Name.Replace('/', '_');
}

/// <param name="Project">The project file with the migrations.</param>
internal sealed record CorpusTarget(string Project, string Framework, IReadOnlyList<CorpusContext> Contexts);

/// <param name="Engine">A provider name of <c>migrationguard.json</c>.</param>
internal sealed record CorpusContext(string Name, string Engine);
