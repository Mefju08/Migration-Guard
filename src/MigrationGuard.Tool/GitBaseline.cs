using MigrationGuard.Core.Release;

namespace MigrationGuard.Tool;

/// <summary>
/// The migrations already present on a git ref, read from the ref's tree without a checkout (ADR-004).
/// </summary>
/// <param name="MigrationIds">Ids found in <c>[Migration("...")]</c> attributes, compared ignoring case. An id that
/// cannot be read is not here, which errs towards analyzing the migration.</param>
/// <param name="ShortSha">Abbreviated SHA of the commit the ref resolved to.</param>
internal sealed record GitBaseline(IReadOnlySet<string> MigrationIds, string ShortSha)
{
    /// <param name="gitRef">Branch, tag, SHA or any other expression naming a single commit.</param>
    /// <param name="workingDirectory">Any directory of the repository; the whole tree is searched regardless.</param>
    /// <param name="searchPath">The <c>PATH</c> value to find git in.</param>
    /// <param name="timeout">Limit for each git process; two minutes by default.</param>
    public static GitBaseline Read(
        string gitRef, string workingDirectory, string? searchPath, TimeSpan? timeout = null)
    {
        GitCommit commit = new GitRepository(workingDirectory, searchPath, "--baseline-ref", timeout).Resolve(gitRef);
        return new GitBaseline(MigrationSources.ReadIds(commit), commit.ShortSha);
    }
}
