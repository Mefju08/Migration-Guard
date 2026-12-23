using System.Diagnostics;
using System.Runtime.ExceptionServices;
using System.Text;
using System.Text.RegularExpressions;

namespace MigrationGuard.Core.Release;

/// <summary>
/// The repository around a directory, read with the git of the machine (ADR-004). Anything uncertain throws, so the
/// run ends as a tool failure rather than with a guess.
/// </summary>
internal sealed partial class GitRepository
{
    private static readonly TimeSpan DefaultTimeout = TimeSpan.FromMinutes(2);

    private readonly Lazy<string> _git;
    private readonly Lazy<string> _topDirectory;
    private readonly string _workingDirectory;
    private readonly TimeSpan _timeout;

    /// <param name="workingDirectory">Any directory of the repository.</param>
    /// <param name="searchPath">The <c>PATH</c> value to find git in.</param>
    /// <param name="requiredBy">The option that needs git, for the message when there is none.</param>
    /// <param name="timeout">Limit for each git process; two minutes by default.</param>
    public GitRepository(string workingDirectory, string? searchPath, string requiredBy, TimeSpan? timeout = null)
    {
        _git = new Lazy<string>(
            () => FindGit(searchPath) ?? throw new FileNotFoundException($"{requiredBy} requires git on PATH."));
        _topDirectory = new Lazy<string>(() => Output("rev-parse", "--show-toplevel").TrimEnd('\r', '\n'));
        _workingDirectory = workingDirectory;
        _timeout = timeout ?? DefaultTimeout;
    }

    [GeneratedRegex(@"\A[0-9a-f]{40}([0-9a-f]{24})?\z", RegexOptions.CultureInvariant)]
    private static partial Regex ObjectIdRegex();

    /// <param name="gitRef">Branch, tag, SHA or any other expression naming a single commit.</param>
    public GitCommit Resolve(string gitRef)
    {
        // git would read such a ref as an option, and some options run a command (--open-files-in-pager).
        if (gitRef.StartsWith('-'))
            throw new ArgumentException($"'{gitRef}' is not a git ref: it starts with '-'.");

        var (exitCode, output, error) = Run("rev-parse", "--verify", "--quiet", $"{gitRef}^{{commit}}");
        if (exitCode is not (0 or 1))
            throw Failure(exitCode, error);

        // Exit 0 alone is not enough: "^HEAD" succeeds and prints "^<sha>".
        string sha = output.Trim();
        if (exitCode == 1 || !ObjectIdRegex().IsMatch(sha))
            throw new InvalidOperationException(
                $"git ref '{gitRef}' could not be resolved to a commit in this repository. CI checkouts are " +
                "often shallow: fetch the full history (actions/checkout with 'fetch-depth: 0'), or run " +
                "'git fetch' for that ref first.");

        return new GitCommit(this, sha);
    }

    /// <summary>The output of <c>git grep</c>; empty when nothing matched. Without a commit among the arguments it
    /// searches the checkout.</summary>
    public string Grep(params string[] arguments)
    {
        var (exitCode, output, error) = Run(["grep", .. arguments]);
        return exitCode is 0 or 1 // 1 = nothing matched
            ? output
            : throw Failure(exitCode, error);
    }

    /// <summary>A file of the checkout.</summary>
    /// <param name="path">Relative to the top directory of the repository.</param>
    public string ReadCheckedOutText(string path) =>
        File.ReadAllText(Path.Combine(_topDirectory.Value, path));

    /// <summary>The output of a git command that has to succeed.</summary>
    public string Output(params string[] arguments)
    {
        var (exitCode, output, error) = Run(arguments);
        return exitCode == 0 ? output : throw Failure(exitCode, error);
    }

    /// <summary>Runs a git command that has to succeed, with input, and reads its output while it runs.</summary>
    /// <param name="timeout">Limit for this process; the one of the repository by default.</param>
    public void Stream(string[] arguments, string input, Action<Stream> readOutput, TimeSpan? timeout = null)
    {
        var (exitCode, error) = Execute(arguments, input, readOutput, timeout ?? _timeout);
        if (exitCode != 0)
            throw Failure(exitCode, error);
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

    private (int ExitCode, string Output, string Error) Run(params string[] arguments)
    {
        string output = "";
        var (exitCode, error) = Execute(arguments, input: null, stream =>
        {
            using var reader = new StreamReader(stream, Encoding.UTF8);
            output = reader.ReadToEnd();
        }, _timeout);
        return (exitCode, output, error);
    }

    private (int ExitCode, string Error) Execute(
        string[] arguments, string? input, Action<Stream> readOutput, TimeSpan timeout)
    {
        // A directory laid out like a bare repository can be committed; run from inside it, git would take
        // the refs from there instead of from the repository around it.
        // Some teams keep their hooks in the repository, and even a diff can run one, or the file monitor.
        string[] settings =
        [
            "-c", "safe.bareRepository=explicit", "-c", "core.hooksPath=/dev/null", "-c", "core.fsmonitor=false",
            "-c", "diff.relative=false",
        ];
        var startInfo = new ProcessStartInfo(_git.Value, [.. settings, .. arguments])
        {
            WorkingDirectory = _workingDirectory,
            RedirectStandardInput = input is not null,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardErrorEncoding = Encoding.UTF8,
            UseShellExecute = false,
        };
        // The tool stays offline: in a partial clone git would otherwise download missing files.
        startInfo.Environment["GIT_NO_LAZY_FETCH"] = "1";

        var elapsed = Stopwatch.StartNew();
        using Process process = Process.Start(startInfo)!;
        // All streams are served concurrently: git blocks once the buffer of any pipe fills up.
        Task output = Task.Run(() =>
        {
            try
            {
                readOutput(process.StandardOutput.BaseStream);
            }
            catch
            {
                // Nobody empties the pipe any more, so git would wait until the timeout and hide this failure.
                process.Kill(entireProcessTree: true);
                throw;
            }
        });
        Task<string> error = process.StandardError.ReadToEndAsync();
        Task written = input is null ? Task.CompletedTask : WriteInput(process, input);
        try
        {
            if (Task.WaitAll([output, error, written], timeout) && process.WaitForExit(Max(timeout - elapsed.Elapsed, TimeSpan.Zero)))
                return (process.ExitCode, error.Result);
        }
        catch (AggregateException ex) when (output.IsFaulted)
        {
            ExceptionDispatchInfo.Throw(ex.InnerException!);
        }

        process.Kill(entireProcessTree: true);
        throw new TimeoutException($"git {arguments[0]} did not finish within {timeout.TotalSeconds:0} seconds.");
    }

    private static TimeSpan Max(TimeSpan left, TimeSpan right) => left > right ? left : right;

    private static async Task WriteInput(Process process, string input)
    {
        try
        {
            await process.StandardInput.WriteAsync(input);
            process.StandardInput.Close();
        }
        catch (IOException)
        {
            // git ended early; its exit code and error output say why.
        }
    }

    private InvalidOperationException Failure(int exitCode, string error) =>
        new($"git failed (exit {exitCode}): {error.Trim()} (run in '{_workingDirectory}')");
}
