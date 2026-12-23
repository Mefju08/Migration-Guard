using System.Text;
using System.Text.RegularExpressions;

namespace MigrationGuard.Tool.Tests;

/// <summary>
/// The projects in <c>MigrationGuard.ReleaseFixtures</c>: one set of contexts, whose migrations were scaffolded by
/// <c>dotnet ef</c> of each EF Core version.
/// </summary>
internal static partial class ReleaseFixture
{
    public const string Ef8 = "Ef8";

    private static readonly (string Version, string Framework)[] Projects =
    [
        (Ef8, "net8.0"),
        ("Ef9", "net8.0"),
#if NET10_0_OR_GREATER
        ("Ef10", "net10.0"),
#endif
#if NET11_0_OR_GREATER
        ("Ef11", "net11.0"),
#endif
    ];

    /// <summary>The versions this host can load.</summary>
    public static TheoryData<string> Versions => [.. Projects.Select(project => project.Version)];

    public static string AssemblyPath(string version) => BuiltAssemblyPath(
        Path.Combine("MigrationGuard.ReleaseFixtures", version),
        Projects.Single(project => project.Version == version).Framework,
        $"MigrationGuard.ReleaseFixtures.{version}");

    public static string BuiltAssemblyPath(string directory, string framework, string name) => Path.Combine(
        TempGitRepository.TestsDirectory(), directory, "bin",
        Directory.GetParent(Path.GetDirectoryName(typeof(ReleaseFixture).Assembly.Location)!)!.Name, // Debug / Release
        framework, $"{name}.dll");

    /// <summary>Ids of the migrations of one context ("Shop", "Parallel", "Shapes"), in order.</summary>
    public static string[] Ids(string version, string context) =>
    [
        .. Sources(version, context)
            .Select(path => Path.GetFileName(path))
            .Where(name => name.EndsWith(".Designer.cs", StringComparison.Ordinal))
            .Select(name => name[..^".Designer.cs".Length])
            .Order(StringComparer.Ordinal),
    ];

    public static string Id(string version, string context, string name) =>
        Ids(version, context).Single(id => id.EndsWith("_" + name, StringComparison.Ordinal));

    /// <summary>Copies the migrations of one context and its snapshot to <c>src/Migrations/{context}</c>.</summary>
    public static void WriteMigrations(TempGitRepository repository, string version, string context)
    {
        foreach (string source in Sources(version, context))
            repository.Write(PathOf(context, Path.GetFileName(source)), File.ReadAllText(source));
    }

    /// <summary>
    /// Commits the context as it was released with <paramref name="last"/>: the migrations up to it and the snapshot of
    /// that time, which EF Core generates like the model of a migration. Then writes the current migrations.
    /// </summary>
    /// <param name="snapshotOf">Name of the migration whose model the snapshot has; <paramref name="last"/> by default.
    /// After a merge of two branches it is not the last one.</param>
    /// <param name="arrange">Changes the files before they are committed.</param>
    public static void Release(
        TempGitRepository repository, string version, string context, string last, string? snapshotOf = null, Action? arrange = null)
    {
        string directory = Path.Combine(repository.Root, PathOf(context, ""));
        if (Directory.Exists(directory))
            Directory.Delete(directory, recursive: true);

        string lastId = Id(version, context, last);
        foreach (string source in Sources(version, context).Where(path => !path.EndsWith("ModelSnapshot.cs", StringComparison.Ordinal)))
        {
            string name = Path.GetFileName(source);
            if (string.CompareOrdinal(name.Split('.')[0], lastId) <= 0)
                repository.Write(PathOf(context, name), File.ReadAllText(source));
        }

        string model = File.ReadAllText(Sources(version, context).Single(path =>
            path.EndsWith($"_{snapshotOf ?? last}.Designer.cs", StringComparison.Ordinal)));
        model = MigrationAttribute().Replace(model, "");
        model = ClassName().Replace(model, $"partial class {context}ContextModelSnapshot : ModelSnapshot");
        repository.Write(
            PathOf(context, $"{context}ContextModelSnapshot.cs"), model.Replace("BuildTargetModel(", "BuildModel(", StringComparison.Ordinal));

        arrange?.Invoke();
        repository.Commit();
        WriteMigrations(repository, version, context);
    }

    public static string PathOf(string context, string fileName) => $"src/Migrations/{context}/{fileName}";

    public static void WriteUtf16(TempGitRepository repository, string relativePath, string content) =>
        File.WriteAllText(repository.Write(relativePath, ""), content, Encoding.Unicode);

    private static string[] Sources(string version, string context) => Directory.GetFiles(Path.Combine(
        TempGitRepository.TestsDirectory(), "MigrationGuard.ReleaseFixtures", version, "Migrations", context));

    [GeneratedRegex(@"[ ]*\[Migration\(.*\)\]\r?\n")]
    private static partial Regex MigrationAttribute();

    [GeneratedRegex(@"partial class \w+")]
    private static partial Regex ClassName();
}
