using MigrationGuard.Core;

namespace MigrationGuard.Tool;

/// <summary>
/// Turns the source paths recorded by the compiler into paths relative to the repository the tool runs in
/// (ADR-005). The recorded path is the build machine's: another checkout, <c>/_/...</c> from a deterministic
/// CI build, or a Windows path read on Linux. It comes from the analyzed assembly, so nothing outside the
/// repository is ever looked up.
/// </summary>
internal sealed class RepositoryPaths(string workingDirectory)
{
    private static readonly StringComparison PathComparison =
        OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    private readonly string _root = FindRoot(workingDirectory);
    private readonly Dictionary<string, string?> _relative = new(StringComparer.Ordinal);

    /// <summary>The result with every location mapped, plus a note when some files are not in the repository.</summary>
    public AnalysisResult Map(AnalysisResult result)
    {
        Diagnostic[] outside = result.Diagnostics
            .Where(d => d.Location is { } location && Relative(location.FilePath) is null)
            .ToArray();
        IReadOnlyList<string> notes = outside.Length == 0
            ? result.Notes
            :
            [
                .. result.Notes,
                $"{outside.Length} finding(s) point at source files that are not in this repository " +
                $"(for example {outside[0].Location!.FilePath}), so a pull request cannot show them next to the " +
                "code. Run the tool in a checkout with the same folder layout as the build.",
            ];

        return result with
        {
            Diagnostics = result.Diagnostics.Select(Map).ToArray(),
            Suppressed = result.Suppressed.Select(s => s with { Diagnostic = Map(s.Diagnostic) }).ToArray(),
            Release = result.Release is { } release ? release with { Unused = release.Unused.Select(Map).ToArray() } : null,
            Notes = notes,
        };
    }

    /// <summary>The path relative to the repository, with forward slashes, or null when the file is not in it.</summary>
    public string? Relative(string path)
    {
        if (!_relative.TryGetValue(path, out string? relative))
            _relative[path] = relative = UnderRoot(path) ?? LongestExistingEnding(path);
        return relative;
    }

    /// <summary>True for a path that <see cref="Map(AnalysisResult)"/> found in the repository. Any other one is absolute
    /// on the build machine, which can have been another operating system.</summary>
    public static bool IsRelative(string path) => path.Length > 0 && path[0] is not ('/' or '\\') && !(path.Length > 1 && path[1] == ':');

    private Diagnostic Map(Diagnostic diagnostic) =>
        diagnostic.Location is { } location && Relative(location.FilePath) is { } relative
            ? diagnostic with { Location = location with { FilePath = relative } }
            : diagnostic;

    private string? UnderRoot(string path)
    {
        // Compared as text first: on Windows, normalizing a recorded network path can already contact its server.
        if (path.Contains('\0') || !Path.IsPathFullyQualified(path) || !path.StartsWith(_root, PathComparison))
            return null;

        string relative = Path.GetRelativePath(_root, path).Replace('\\', '/');
        return Path.IsPathRooted(relative) || relative == ".." || relative.StartsWith("../", StringComparison.Ordinal)
            ? null
            : relative;
    }

    private string? LongestExistingEnding(string path)
    {
        string[] segments = path.Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries);
        // An ending with ".." or a drive letter could lead out of the repository, so start after the last one.
        int first = Array.FindLastIndex(segments, segment => segment == ".." || segment.Contains(':')) + 1;
        for (int start = first; start < segments.Length; start++)
        {
            string ending = string.Join('/', segments[start..]);
            if (File.Exists(Path.Combine(_root, ending)))
                return ending;
        }

        return null;
    }

    /// <summary>The nearest directory with <c>.git</c> — a directory, or a file in a worktree — because GitHub
    /// resolves paths from the repository root. Without one, the starting directory.</summary>
    private static string FindRoot(string workingDirectory)
    {
        string start = Path.GetFullPath(workingDirectory);
        for (string? directory = start; directory is not null; directory = Path.GetDirectoryName(directory))
        {
            if (Path.Exists(Path.Combine(directory, ".git")))
                return directory;
        }

        return start;
    }
}
