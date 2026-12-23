using System.Text;

namespace MigrationGuard.Core.Release;

/// <summary>A file in the tree of a commit.</summary>
internal readonly record struct TreeFile(string Path, string ObjectId);

/// <summary>One commit, read without a checkout.</summary>
internal sealed class GitCommit
{
    private const string Blob = "blob";

    private readonly Lazy<IReadOnlyList<TreeFile>> _files;

    public GitCommit(GitRepository repository, string sha)
    {
        Repository = repository;
        Sha = sha;
        _files = new Lazy<IReadOnlyList<TreeFile>>(ListFiles);
    }

    public GitRepository Repository { get; }

    public string Sha { get; }

    public string ShortSha => Sha[..7];

    /// <summary>Every file of the commit, wherever in the repository the working directory is. Submodules are not
    /// followed.</summary>
    public IReadOnlyList<TreeFile> Files => _files.Value;

    /// <summary>
    /// Files of the commit whose content is nowhere in the checkout any more. One that was only moved is not among them.
    /// Git compares, so line ends that it converts do not count.
    /// </summary>
    public IReadOnlyList<string> FilesChangedSince() => Repository.Output(
        "diff", "--name-only", "-z", "--no-ext-diff", "--ignore-submodules=all", "--find-renames=100%", "--diff-filter=DMT", Sha, "--").Split('\0', StringSplitOptions.RemoveEmptyEntries);

    /// <param name="path">Relative to the top directory of the repository.</param>
    public string ReadText(string path) => Repository.Output("cat-file", Blob, $"{Sha}:{path}");

    /// <summary>
    /// Passes the content of the files on, in their order. A file over <paramref name="maxSize"/> bytes is passed on
    /// as null.
    /// </summary>
    /// <param name="timeout">Limit for all of them; the one of the repository by default.</param>
    /// <exception cref="TimeoutException">It took longer.</exception>
    public void ReadFiles(
        IReadOnlyCollection<TreeFile> files, int maxSize, Action<TreeFile, byte[]?> onContent, TimeSpan? timeout = null) =>
        Repository.Stream(
            ["cat-file", "--batch"],
            string.Concat(files.Select(file => file.ObjectId + "\n")),
            output =>
            {
                // The headers are read byte by byte.
                using var buffered = new BufferedStream(output, 1 << 16);
                foreach (TreeFile file in files)
                    onContent(file, ReadObject(buffered, file, maxSize));
            },
            timeout);

    private IReadOnlyList<TreeFile> ListFiles() =>
    [
        // "<mode> <type> <object id>\t<path>"; the type of a submodule is "commit".
        .. from entry in Repository.Output("ls-tree", "-r", "-z", "--full-tree", Sha).Split('\0', StringSplitOptions.RemoveEmptyEntries)
           let tab = entry.IndexOf('\t')
           let description = entry[..tab].Split(' ')
           where description[1] == Blob
           select new TreeFile(entry[(tab + 1)..], description[2]),
    ];

    /// <summary>Reads one answer of <c>cat-file --batch</c>: "&lt;object id> &lt;type> &lt;size>", the content, a line end.</summary>
    private static byte[]? ReadObject(Stream output, TreeFile file, int maxSize)
    {
        var header = new StringBuilder();
        for (int next = output.ReadByte(); next != '\n'; next = output.ReadByte())
        {
            if (next < 0)
                throw new InvalidOperationException($"git did not return the content of '{file.Path}'.");
            header.Append((char)next);
        }

        // "<object id> missing": a partial clone without this file.
        string[] description = header.ToString().Split(' ');
        if (description.Length != 3 || description[1] != Blob)
            throw new InvalidOperationException(
                $"the content of '{file.Path}' is not in this clone. Fetch the full history without a filter.");

        long size = long.Parse(description[2]);
        if (size <= maxSize)
        {
            var content = new byte[size];
            output.ReadExactly(content);
            output.ReadByte();
            return content;
        }

        var skipped = new byte[81920];
        for (long left = size + 1; left > 0; left -= skipped.Length)
            output.ReadExactly(skipped, 0, (int)Math.Min(left, skipped.Length));
        return null;
    }
}
