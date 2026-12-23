using System.Diagnostics;

namespace MigrationGuard.Tool.Tests;

/// <summary>A throwaway git repository in the temp directory, deleted on dispose.</summary>
internal sealed class TempGitRepository : IDisposable
{
    public TempGitRepository()
    {
        Directory.CreateDirectory(Root);
        Git("init", "--quiet", "--initial-branch=main");
    }

    private TempGitRepository(string root) => Root = root;

    public string Root { get; } = Path.Combine(Path.GetTempPath(), $"mg-git-{Guid.NewGuid():N}");

    /// <summary>A clone that leaves the file contents on the server (<c>--filter=blob:none</c>).</summary>
    public TempGitRepository PartialClone()
    {
        Configure("[uploadpack]\n\tallowFilter = true\n");
        string target = Path.Combine(Path.GetTempPath(), $"mg-git-{Guid.NewGuid():N}");
        Git("clone", "--quiet", "--no-checkout", "--filter=blob:none", new Uri(Root).AbsoluteUri, target);
        return new TempGitRepository(target);
    }

    public string Write(string relativePath, string content)
    {
        string path = Path.Combine(Root, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
        return path;
    }

    /// <summary>Copies the fixture migrations' sources (all three contexts) into the working tree.</summary>
    public void WriteFixtureMigrations(string? only = null, string? except = null)
    {
        string source = Path.Combine(TestsDirectory(), "MigrationGuard.Fixtures", "Migrations");
        foreach (string file in Directory.EnumerateFiles(source, "*.cs", SearchOption.AllDirectories))
        {
            string name = Path.GetFileName(file);
            if ((only is null || name.StartsWith(only, StringComparison.Ordinal))
                && (except is null || !name.StartsWith(except, StringComparison.Ordinal)))
                Write(
                    Path.Combine("src", "Migrations", Path.GetRelativePath(source, file)), File.ReadAllText(file));
        }
    }

    /// <summary>Commits everything in the working tree.</summary>
    public void Commit()
    {
        Git("add", "--all");
        Git("commit", "--quiet", "--allow-empty", "--message", "test");
    }

    public string HeadSha() => Git("rev-parse", "HEAD").Trim();

    /// <summary>Appends to the repository's own config file; one <c>git config</c> process per setting is slow.</summary>
    public void Configure(string settings) => File.AppendAllText(Path.Combine(Root, ".git", "config"), settings);

    public string Git(params string[] arguments)
    {
        var startInfo = new ProcessStartInfo("git")
        {
            WorkingDirectory = Root,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        // Independent of the machine's git identity, signing and line-ending settings.
        foreach (string setting in new[]
                 {
                     "user.name=test", "user.email=test@example.invalid", "commit.gpgsign=false",
                     "core.autocrlf=false", "core.safecrlf=false",
                 })
        {
            startInfo.ArgumentList.Add("-c");
            startInfo.ArgumentList.Add(setting);
        }

        foreach (string argument in arguments)
            startInfo.ArgumentList.Add(argument);

        using Process process = Process.Start(startInfo)!;
        Task<string> error = process.StandardError.ReadToEndAsync();
        string output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        Assert.True(process.ExitCode == 0, $"git {string.Join(' ', arguments)}: {error.Result}");
        return output;
    }

    public static string TestsDirectory() => Path.GetFullPath(Path.Combine(
        Path.GetDirectoryName(typeof(TempGitRepository).Assembly.Location)!, "..", "..", "..", "..", "..", "tests"));

    public void Dispose()
    {
        // git marks object files read-only, which Directory.Delete refuses on Windows.
        foreach (string file in Directory.EnumerateFiles(Root, "*", SearchOption.AllDirectories))
            File.SetAttributes(file, FileAttributes.Normal);
        Directory.Delete(Root, recursive: true);
    }
}
