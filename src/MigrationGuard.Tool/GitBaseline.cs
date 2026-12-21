using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;

namespace MigrationGuard.Tool;

/// <summary>
/// The migrations already present on a git ref, read from the ref's tree without a checkout (ADR-004).
/// Anything uncertain throws, so the run ends as a tool failure rather than skipping a migration.
/// </summary>
/// <param name="MigrationIds">Ids found in <c>[Migration("...")]</c> attributes, compared ignoring case.</param>
/// <param name="ShortSha">Abbreviated SHA of the commit the ref resolved to.</param>
internal sealed partial record GitBaseline(IReadOnlySet<string> MigrationIds, string ShortSha)
{
    /// <summary>
    /// The <c>[Migration("id")]</c> attribute, also qualified or spelled <c>MigrationAttribute</c>. Used
    /// by both <c>git grep -E</c> and .NET, hence limited to the syntax the two share. An id that is not
    /// a literal does not match, which errs towards analyzing the migration.
    /// </summary>
    private const string AttributePattern =
        "\\[[ \t]*([A-Za-z0-9_]+(\\.|::))*Migration(Attribute)?[ \t]*\\([ \t]*\"([^\"]+)\"[ \t]*\\)";

    private const int IdGroup = 4;

    private static readonly TimeSpan DefaultTimeout = TimeSpan.FromMinutes(2);

    [GeneratedRegex(AttributePattern, RegexOptions.CultureInvariant)]
    private static partial Regex AttributeRegex();

    [GeneratedRegex(@"\A[0-9a-f]{40}([0-9a-f]{24})?\z", RegexOptions.CultureInvariant)]
    private static partial Regex ObjectIdRegex();

    /// <param name="gitRef">Branch, tag, SHA or any other expression naming a single commit.</param>
    /// <param name="workingDirectory">Any directory of the repository; the whole tree is searched regardless.</param>
    /// <param name="searchPath">The <c>PATH</c> value to find git in.</param>
    /// <param name="timeout">Limit for each git process; two minutes by default.</param>
    public static GitBaseline Read(
        string gitRef, string workingDirectory, string? searchPath, TimeSpan? timeout = null)
    {
        // git would read such a ref as an option, and some options run a command (--open-files-in-pager).
        if (gitRef.StartsWith('-'))
            throw new ArgumentException($"'{gitRef}' is not a git ref: it starts with '-'.");

        string git = FindGit(searchPath)
            ?? throw new FileNotFoundException("--baseline-ref requires git on PATH.");

        GitOutput Run(params string[] arguments) =>
            RunGit(git, arguments, workingDirectory, timeout ?? DefaultTimeout);

        GitOutput resolved = Run("rev-parse", "--verify", "--quiet", $"{gitRef}^{{commit}}");
        if (resolved.ExitCode is not (0 or 1))
            throw Failure(resolved);

        // Exit 0 alone is not enough: "^HEAD" succeeds and prints "^<sha>".
        string sha = resolved.Output.Trim();
        if (resolved.ExitCode == 1 || !ObjectIdRegex().IsMatch(sha))
            throw new InvalidOperationException(
                $"git ref '{gitRef}' could not be resolved to a commit in this repository. CI checkouts are " +
                "often shallow: fetch the full history (actions/checkout with 'fetch-depth: 0'), or run " +
                "'git fetch' for that ref first.");

        // -a, not -I: generated files are often marked "-diff" in .gitattributes, which makes them binary.
        GitOutput matches = Run(
            "grep", "-h", "-o", "-a", "-E", "--no-color", "-e", AttributePattern, sha, "--", ":(top)*.cs");
        if (matches.ExitCode is not (0 or 1)) // 1 = nothing matched
            throw Failure(matches);

        return new GitBaseline(
            AttributeRegex().Matches(matches.Output)
                .Select(match => match.Groups[IdGroup].Value)
                .ToHashSet(StringComparer.OrdinalIgnoreCase),
            sha[..7]);
    }

    /// <summary>
    /// Resolves git from absolute <c>PATH</c> entries only. Starting a process by bare name also looks in
    /// the current directory, which here is the analyzed checkout — possibly someone else's pull request.
    /// </summary>
    private static string? FindGit(string? searchPath)
    {
        string fileName = OperatingSystem.IsWindows() ? "git.exe" : "git";
        return (searchPath ?? string.Empty)
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(directory => directory.Trim('"'))
            .Where(Path.IsPathFullyQualified)
            .Select(directory => Path.Combine(directory, fileName))
            .FirstOrDefault(File.Exists);
    }

    private static GitOutput RunGit(string git, string[] arguments, string workingDirectory, TimeSpan timeout)
    {
        // A directory laid out like a bare repository can be committed; run from inside it, git would take
        // the refs from there instead of from the repository around it.
        var startInfo = new ProcessStartInfo(git, ["-c", "safe.bareRepository=explicit", .. arguments])
        {
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            UseShellExecute = false,
        };
        // The tool stays offline: in a partial clone git would otherwise download missing files.
        startInfo.Environment["GIT_NO_LAZY_FETCH"] = "1";

        using Process process = Process.Start(startInfo)!;
        // Both streams are drained concurrently: git blocks once either pipe's buffer fills up.
        Task<string> output = process.StandardOutput.ReadToEndAsync();
        Task<string> error = process.StandardError.ReadToEndAsync();
        if (!Task.WaitAll([output, error], timeout) || !process.WaitForExit(timeout))
        {
            process.Kill(entireProcessTree: true);
            throw new TimeoutException($"git {arguments[0]} did not finish within {timeout.TotalSeconds:0} seconds.");
        }

        return new GitOutput(process.ExitCode, output.Result, error.Result);
    }

    private static InvalidOperationException Failure(GitOutput result) =>
        new($"git failed (exit {result.ExitCode}): {result.Error.Trim()}");

    private readonly record struct GitOutput(int ExitCode, string Output, string Error);
}
