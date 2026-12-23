namespace MigrationGuard.Core.Release;

/// <summary>Where the sources of a release mention one object of the database.</summary>
/// <param name="First">The first places, in the order of the tree.</param>
/// <param name="Count">Lines in all files, those in <paramref name="First"/> included.</param>
internal sealed record SourceMentions(IReadOnlyList<SourceLocation> First, int Count);

/// <param name="Mentions">One entry per object searched for, in the same order.</param>
/// <param name="UnreadFiles">Files over the size limit, so a mention in them is not known.</param>
internal sealed record SourceSearchResult(IReadOnlyList<SourceMentions> Mentions, IReadOnlyList<string> UnreadFiles);

/// <summary>
/// Searches every file of a commit for names as whole words. The content is read here and not left to
/// <c>git grep</c>, which skips UTF-16, does not fold the case of all letters and depends on attributes and settings.
/// Submodules and the content behind Git LFS pointers are not part of the commit. In a file saved in a legacy code
/// page only names in ASCII are found.
/// </summary>
internal static class SourceSearch
{
    private const int MaxPlaces = 3;

    /// <summary>GitHub accepts no larger file, and a source is never close to it.</summary>
    private const int MaxFileSize = 100 * 1024 * 1024;

    /// <param name="commit">The release.</param>
    /// <param name="objects">For each object the names it goes by: column and property, table and entity.</param>
    /// <param name="excludedFiles">Paths not to search.</param>
    /// <param name="maxFileSize">In bytes.</param>
    /// <param name="timeout">Two minutes by default.</param>
    /// <exception cref="TimeoutException">The search took longer.</exception>
    public static SourceSearchResult Find(
        GitCommit commit,
        IReadOnlyList<IReadOnlyCollection<string>> objects,
        IReadOnlySet<string> excludedFiles,
        int maxFileSize = MaxFileSize,
        TimeSpan? timeout = null)
    {
        var places = objects.Select(_ => new List<SourceLocation>()).ToArray();
        var counts = new int[objects.Count];
        var unread = new List<string>();

        commit.ReadFiles(
            [.. commit.Files.Where(file => !excludedFiles.Contains(file.Path))],
            maxFileSize,
            (file, content) =>
            {
                if (content is null)
                {
                    unread.Add(file.Path);
                    return;
                }

                var found = new bool[objects.Count];
                foreach (string text in SourceText.Candidates(content))
                {
                    for (int i = 0; i < objects.Count; i++)
                    {
                        if (found[i])
                            continue;

                        SortedSet<int> lines = MentioningLines(text, objects[i]);
                        found[i] = lines.Count > 0;
                        counts[i] += lines.Count;
                        places[i].AddRange(lines.Take(MaxPlaces - places[i].Count).Select(line => new SourceLocation(file.Path, line)));
                    }
                }
            },
            timeout);

        return new SourceSearchResult([.. places.Zip(counts, (first, count) => new SourceMentions(first, count))], unread);
    }

    /// <summary>1-based numbers of the lines with any of the names.</summary>
    private static SortedSet<int> MentioningLines(string text, IReadOnlyCollection<string> names)
    {
        var lines = new SortedSet<int>();
        foreach (string name in names)
        {
            int line = 1;
            int counted = 0;
            for (int index = WholeWords.IndexOf(text, name, 0); index >= 0;)
            {
                line += text.AsSpan(counted, index - counted).Count('\n');
                counted = index;
                lines.Add(line);

                int lineEnd = text.IndexOf('\n', index);
                index = lineEnd < 0 ? -1 : WholeWords.IndexOf(text, name, lineEnd);
            }
        }

        return lines;
    }
}
