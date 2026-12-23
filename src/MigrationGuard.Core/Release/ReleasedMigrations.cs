namespace MigrationGuard.Core.Release;

/// <summary>
/// The migrations of one context that a released commit has. The model of the last one stands for the model of the
/// release, but only when the snapshot on the commit confirms it: after a merge of two branches it does not have the
/// changes of the other branch.
/// </summary>
/// <param name="Commit">The release.</param>
/// <param name="Ids">Those of the analyzed assembly that are on the commit, compared ignoring case.</param>
/// <param name="LastId">The latest of them; null when there is none.</param>
/// <param name="Uncertainty">Why its model may not be the one of the release; null when it is.</param>
/// <param name="SourceFiles">Files on the commit that hold nothing but these migrations as the assembly has them, and the
/// snapshot.</param>
/// <param name="ModelFiles"><see cref="MigrationSources.ModelFilesInCheckout"/>.</param>
internal sealed record ReleasedMigrations(
    GitCommit Commit,
    IReadOnlySet<string> Ids,
    string? LastId,
    string? Uncertainty,
    IReadOnlySet<string> SourceFiles,
    Lazy<ILookup<string, string>> ModelFiles)
{
    private const string DesignerSuffix = ".Designer.cs";

    /// <param name="commit">The release. The checkout around it must be the one the assembly was built from.</param>
    /// <param name="contextName">Name of the <c>DbContext</c> without its namespace.</param>
    /// <param name="assemblyIds">Ids of the migrations of that context in the assembly.</param>
    public static ReleasedMigrations Read(GitCommit commit, string contextName, IReadOnlyCollection<string> assemblyIds)
    {
        IReadOnlyList<MigrationSourceFile> sources = MigrationSources.OnCommit(commit);
        var onCommit = sources.SelectMany(source => source.MigrationIds).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var ids = assemblyIds.Where(onCommit.Contains).ToHashSet(StringComparer.OrdinalIgnoreCase);
        string? lastId = ids.Max(StringComparer.Ordinal);

        MigrationSourceFile[] snapshots = SnapshotsOf(contextName, sources, lastId);

        // A file that is not named after its migration may have code of the application too.
        string[] generated =
        [
            .. sources
                .Where(source => source.MigrationIds.Any(id =>
                    ids.Contains(id) && Path.GetFileName(source.Path).StartsWith(id + ".", StringComparison.OrdinalIgnoreCase)))
                .Select(source => source.Path),
        ];
        // A migration is a pair of files, and only the generated half has the attribute.
        IEnumerable<string> written = generated
            .Where(path => path.EndsWith(DesignerSuffix, StringComparison.OrdinalIgnoreCase))
            .Select(path => path[..^DesignerSuffix.Length] + ".cs");
        // The assembly tells what a released migration ran, unless somebody edited it since.
        IEnumerable<string> edited = commit.FilesChangedSince()
            .Where(path => !path.EndsWith(DesignerSuffix, StringComparison.OrdinalIgnoreCase));
        var modelFiles = new Lazy<ILookup<string, string>>(() => MigrationSources.ModelFilesInCheckout(commit.Repository));
        return new ReleasedMigrations(
            commit,
            ids,
            lastId,
            FindUncertainty(commit, contextName, lastId, snapshots, modelFiles, assemblyIds.Where(id => !ids.Contains(id))),
            generated.Concat(written).Except(edited).Concat(snapshots.Select(source => source.Path)).ToHashSet(StringComparer.Ordinal),
            modelFiles);
    }

    private static string? FindUncertainty(
        GitCommit commit,
        string contextName,
        string? lastId,
        MigrationSourceFile[] snapshots,
        Lazy<ILookup<string, string>> modelFiles,
        IEnumerable<string> newIds)
    {
        if (FindUnreadableMigration(commit, newIds) is { } unreadable)
            return unreadable;
        if (lastId is null)
            return $"the release has no migration of {contextName}";
        if (snapshots.Length != 1)
            return $"the release has {Count(snapshots.Length, "model snapshot")} of {contextName}";

        string[] designers = [.. modelFiles.Value[lastId]];
        if (designers.Length != 1)
            return $"the checkout has {Count(designers.Length, "file")} with the model of the migration {lastId}";

        IEnumerable<string> released = MigrationSources.ModelLines(
            commit.ReadText(snapshots[0].Path), MigrationSources.SnapshotMethod);
        IEnumerable<string> current = MigrationSources.ModelLines(
            commit.Repository.ReadCheckedOutText(designers[0]), MigrationSources.MigrationMethod);
        return released.SequenceEqual(current)
            ? null
            : $"the model snapshot of {contextName} on the release differs from the model of its last migration, {lastId}. " +
              "Two merged branches leave them different; a release with an empty migration on top can be compared";
    }

    /// <summary>
    /// An id that is not a literal, or a file in UTF-16, hides a released migration, and the one before it would speak
    /// for the release. EF Core names both files of a migration after its id, so the name still shows it.
    /// </summary>
    private static string? FindUnreadableMigration(GitCommit commit, IEnumerable<string> newIds)
    {
        (string Id, string Prefix)[] names = [.. newIds.Select(id => (id, id + "."))];
        foreach (TreeFile file in commit.Files.Where(file => file.Path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)))
        {
            string fileName = Path.GetFileName(file.Path);
            foreach (var (id, prefix) in names)
            {
                if (fileName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    return $"the release has the file {file.Path}, but no readable [Migration(\"{id}\")] attribute";
            }
        }

        return null;
    }

    /// <summary>Contexts of different projects can share a name, so the directory of the last migration decides.</summary>
    private static MigrationSourceFile[] SnapshotsOf(
        string contextName, IReadOnlyList<MigrationSourceFile> sources, string? lastId)
    {
        MigrationSourceFile[] all = [.. sources.Where(source => source.HasSnapshotModel && source.Contexts.Contains(contextName))];
        if (lastId is null)
            return all;

        var directories = sources
            .Where(source => source.MigrationIds.Contains(lastId))
            .Select(source => Path.GetDirectoryName(source.Path))
            .ToHashSet();
        MigrationSourceFile[] nearby = [.. all.Where(source => directories.Contains(Path.GetDirectoryName(source.Path)))];
        return nearby.Length > 0 ? nearby : all;
    }

    private static string Count(int count, string noun) => count == 0 ? $"no {noun}" : $"{count} {noun}s";
}
