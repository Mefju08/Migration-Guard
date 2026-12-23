using System.Text;
using MigrationGuard.Core.Release;

namespace MigrationGuard.Tool.Tests;

/// <summary>Pins the behaviour of the real <c>git ls-tree</c> and <c>git cat-file</c> that reading a release relies on.</summary>
public sealed class GitCommitTests : IDisposable
{
    private readonly TempGitRepository _repository = new();

    public void Dispose() => _repository.Dispose();

    [Fact]
    public void Files_FromASubdirectory_ListsTheWholeCommitOnly()
    {
        _repository.Write("src/a.cs", "a");
        _repository.Write("docs/zażółć gęślą.txt", "b");
        _repository.Commit();
        _repository.Write("later.cs", "c");

        GitCommit commit = Resolve(_repository, "src");

        Assert.Equal(["docs/zażółć gęślą.txt", "src/a.cs"], commit.Files.Select(file => file.Path).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void ReadFiles_PassesTheContentOnInOrder()
    {
        _repository.Write("a.txt", "one\nzażółć\n");
        _repository.Write("b.txt", "");
        _repository.Write("c.txt", "0123456789");
        _repository.Write("d.txt", "last");
        _repository.Commit();
        GitCommit commit = Resolve(_repository);

        List<string?> Read(int maxSize)
        {
            var contents = new List<string?>();
            commit.ReadFiles(commit.Files, maxSize, (_, content) => contents.Add(content is null ? null : Encoding.UTF8.GetString(content)));
            return contents;
        }

        Assert.Equal(["one\nzażółć\n", "", "0123456789", "last"], Read(maxSize: 20));
        Assert.Equal([null, "", null, "last"], Read(maxSize: 9));
    }

    [Fact]
    public void ReadFiles_ManyFiles_DoesNotBlockOnFullPipes()
    {
        // More object ids and more content than the buffer of a pipe holds.
        _repository.Write("a.txt", new string('x', 100));
        _repository.Commit();
        GitCommit commit = Resolve(_repository);

        int count = 0;
        commit.ReadFiles([.. Enumerable.Repeat(commit.Files.Single(), 3000)], int.MaxValue, (_, _) => count++);

        Assert.Equal(3000, count);
    }

    [Fact]
    public void ReadFiles_ContentMissingFromAPartialClone_Fails()
    {
        _repository.Write("a.txt", "one");
        _repository.Commit();
        using TempGitRepository clone = _repository.PartialClone();
        GitCommit commit = Resolve(clone);

        InvalidOperationException ex = Assert.Throws<InvalidOperationException>(
            () => commit.ReadFiles(commit.Files, int.MaxValue, (_, _) => { }));

        Assert.Contains("'a.txt' is not in this clone", ex.Message);
    }

    [Fact]
    public void ReadFiles_TheReaderFails_ReportsItsException()
    {
        // Large enough for git to be still writing when the reader gives up.
        _repository.Write("a.txt", new string('x', 5_000_000));
        _repository.Write("b.txt", new string('y', 5_000_000));
        _repository.Commit();
        GitCommit commit = Resolve(_repository);

        Assert.Throws<NotSupportedException>(
            () => commit.ReadFiles(commit.Files, int.MaxValue, (_, _) => throw new NotSupportedException()));
    }

    [Fact]
    public void FilesChangedSince_ListsWhatTheCheckoutNoLongerHas()
    {
        _repository.Write("same.cs", "1");
        _repository.Write("edited.cs", "2");
        _repository.Write("deleted.cs", "3");
        _repository.Write("old/moved.cs", "4");
        _repository.Commit();
        _repository.Write("edited.cs", "changed");
        _repository.Write("new.cs", "5");
        _repository.Git("rm", "--quiet", "deleted.cs");
        _repository.Git("mv", "old", "new");
        _repository.Configure("[diff]\n\trelative = true\n\tnoprefix = true\n[color]\n\tui = always\n");

        Assert.Equal(["deleted.cs", "edited.cs"], Resolve(_repository, "new").FilesChangedSince().Order(StringComparer.Ordinal));
    }

    [Fact]
    public void FilesChangedSince_RunsNoHookOfTheRepository()
    {
        // Git writes the index when only the time of a file changed, and some teams keep their hooks in the repository.
        string file = _repository.Write("a.cs", "1");
        string hook = _repository.Write("hooks/post-index-change", "#!/bin/sh\necho > hook-ran\n");
        if (!OperatingSystem.IsWindows())
            File.SetUnixFileMode(hook, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        _repository.Commit();
        _repository.Configure("[core]\n\thooksPath = hooks\n");
        File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddHours(-1));

        Assert.Empty(Resolve(_repository).FilesChangedSince());
        Assert.False(File.Exists(Path.Combine(_repository.Root, "hook-ran")));
    }

    [Fact]
    public void WithoutGit_NamesTheOptionThatNeedsIt()
    {
        FileNotFoundException ex = Assert.Throws<FileNotFoundException>(
            () => new GitRepository(_repository.Root, searchPath: "", "--release-ref").Resolve("HEAD"));

        Assert.Equal("--release-ref requires git on PATH.", ex.Message);
    }

    internal static GitCommit Resolve(TempGitRepository repository, string subdirectory = "") =>
        new GitRepository(
            Path.Combine(repository.Root, subdirectory), Environment.GetEnvironmentVariable("PATH"), "--release-ref").Resolve("HEAD");
}
