using System.Text.RegularExpressions;

namespace MigrationGuard.Core.Release;

/// <summary>A C# file with migrations or a model snapshot, as far as it can be told without a compiler.</summary>
/// <param name="Path">Relative to the top directory of the repository, with <c>/</c>.</param>
/// <param name="MigrationIds">Ids found in <c>[Migration("...")]</c> attributes, compared ignoring case.</param>
/// <param name="Contexts">Names of the types in <c>[DbContext(typeof(...))]</c>, without namespaces.</param>
/// <param name="HasSnapshotModel">It has a <c>BuildModel</c> method.</param>
/// <param name="HasMigrationModel">It has a <c>BuildTargetModel</c> method.</param>
internal sealed record MigrationSourceFile(
    string Path,
    IReadOnlySet<string> MigrationIds,
    IReadOnlySet<string> Contexts,
    bool HasSnapshotModel,
    bool HasMigrationModel);

/// <summary>Finds EF Core's generated code in a repository with <c>git grep</c>.</summary>
internal static partial class MigrationSources
{
    public const string SnapshotMethod = "BuildModel";
    public const string MigrationMethod = "BuildTargetModel";

    /// <summary>
    /// The <c>[Migration("id")]</c> attribute, also qualified or spelled <c>MigrationAttribute</c>. Like the other
    /// patterns it is used by both <c>git grep -E</c> and .NET, hence limited to the syntax the two share. An id that
    /// is not a literal does not match.
    /// </summary>
    private const string MigrationPattern =
        "\\[[ \t]*([A-Za-z0-9_]+(\\.|::))*Migration(Attribute)?[ \t]*\\([ \t]*\"([^\"]+)\"[ \t]*\\)";

    private const int IdGroup = 4;

    private const string ContextPattern =
        "DbContext(Attribute)?[ \t]*\\([ \t]*typeof[ \t]*\\([ \t]*([^) \t]+)[ \t]*\\)";

    private const int ContextGroup = 2;

    private const string ModelPattern = $"void[ \t]+({SnapshotMethod}|{MigrationMethod})[ \t]*\\(";

    private const int MethodGroup = 1;

    private const string CSharpFiles = ":(top)*.cs";

    [GeneratedRegex(MigrationPattern, RegexOptions.CultureInvariant)]
    private static partial Regex MigrationRegex();

    [GeneratedRegex(ContextPattern, RegexOptions.CultureInvariant)]
    private static partial Regex ContextRegex();

    [GeneratedRegex(ModelPattern, RegexOptions.CultureInvariant)]
    private static partial Regex ModelRegex();

    /// <summary>The ids of all migrations on the commit, whatever their context.</summary>
    public static IReadOnlySet<string> ReadIds(GitCommit commit)
    {
        // -a, not -I: generated files are often marked "-diff" in .gitattributes, which makes them binary.
        string output = commit.Repository.Grep(
            "-h", "-o", "-a", "-E", "--no-color", "-e", MigrationPattern, commit.Sha, "--", CSharpFiles);
        return MigrationRegex().Matches(output)
            .Select(match => match.Groups[IdGroup].Value)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    public static IReadOnlyList<MigrationSourceFile> OnCommit(GitCommit commit) =>
        Read(commit.Repository, [commit.Sha], pathPrefix: commit.Sha + ":");

    /// <summary>The files as they are in the checkout now, also those not added to git yet.</summary>
    public static IReadOnlyList<MigrationSourceFile> InCheckout(GitRepository repository) =>
        Read(repository, ["--untracked"], pathPrefix: "");

    /// <summary>Path of the file with the model of each migration, by id. More than one when projects have copies.</summary>
    public static ILookup<string, string> ModelFilesInCheckout(GitRepository repository) =>
        InCheckout(repository)
            .Where(source => source.HasMigrationModel)
            .SelectMany(source => source.MigrationIds, (source, id) => (Id: id, source.Path))
            .ToLookup(file => file.Id, file => file.Path, StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The lines of the method that builds the model, up to the end of the file. EF Core generates the same ones for a
    /// snapshot and for the migration it was saved with. White space around a line does not count.
    /// </summary>
    public static IEnumerable<string> ModelLines(string source, string method)
    {
        Match header = ModelRegex().Matches(source).First(match => match.Groups[MethodGroup].Value == method);
        return source[(header.Index + header.Length)..]
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    }

    private static IReadOnlyList<MigrationSourceFile> Read(GitRepository repository, string[] where, string pathPrefix)
    {
        // Settings of a person (grep.lineNumber, grep.column, submodule.recurse) would change the lines.
        string output = repository.Grep(
        [
            "-o", "-a", "-z", "-E", "--full-name", "--no-color", "--no-line-number", "--no-column",
            "--no-recurse-submodules", "-e", MigrationPattern, "-e", ContextPattern, "-e", ModelPattern, .. where, "--", CSharpFiles,
        ]);

        // "<path>\0<match>\n". Only the match cannot have a line break: a path can, outside Windows.
        var matches = new List<(string Path, string Text)>();
        for (int start = 0; start < output.Length;)
        {
            int separator = output.IndexOf('\0', start);
            int end = output.IndexOf('\n', separator);
            matches.Add((output[(start + pathPrefix.Length)..separator], output[(separator + 1)..end]));
            start = end + 1;
        }

        return [.. matches.GroupBy(match => match.Path, match => match.Text).Select(file => Describe(file.Key, [.. file]))];
    }

    private static MigrationSourceFile Describe(string path, string[] matches)
    {
        string[] Values(Regex pattern, int group) =>
            [.. matches.Select(text => pattern.Match(text)).Where(match => match.Success).Select(match => match.Groups[group].Value)];

        string[] methods = Values(ModelRegex(), MethodGroup);
        return new MigrationSourceFile(
            path,
            Values(MigrationRegex(), IdGroup).ToHashSet(StringComparer.OrdinalIgnoreCase),
            Values(ContextRegex(), ContextGroup)
                .Select(name => name[(name.LastIndexOfAny(['.', ':']) + 1)..])
                .ToHashSet(StringComparer.Ordinal),
            methods.Contains(SnapshotMethod),
            methods.Contains(MigrationMethod));
    }
}
