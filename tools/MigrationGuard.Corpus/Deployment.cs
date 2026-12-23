using MigrationGuard.Core.Release;

namespace MigrationGuard.Corpus;

/// <summary>
/// A commit of the main line that brought migrations, taken for one deployment. A merge brings what its branch has, so the
/// commit before it is the version that was running, with the sources and the snapshot of that day.
/// </summary>
/// <param name="Before">The commit before it on the main line; null when it is the first one.</param>
/// <param name="Migrations">Ids, in order.</param>
internal sealed record Deployment(string Commit, string? Before, IReadOnlyList<string> Migrations)
{
    /// <summary>In the order of the main line. A migration belongs to the first commit that has a file with its name,
    /// wherever that is, because projects move and copy their migrations later. One that no file is named after is in none.</summary>
    public static IReadOnlyList<Deployment> Of(GitRepository repository, IEnumerable<string> migrationIds)
    {
        // Renames count as added: a migration that was made again has a new id and so a new name.
        string log = repository.Output(
            "-c", "core.quotePath=false", "log", "--first-parent", "-m", "--reverse", "--no-renames", "--diff-filter=A", "--name-only",
            "--no-color", "--no-show-signature", "--format=format:%x00%H %P", "HEAD", "--", ":(top)*.cs");
        Dictionary<string, string> waiting = migrationIds.ToDictionary(id => id + ".cs", StringComparer.OrdinalIgnoreCase);
        var deployments = new List<Deployment>();
        foreach (string entry in log.Split('\0', StringSplitOptions.RemoveEmptyEntries))
        {
            string[] lines = entry.Split('\n', StringSplitOptions.RemoveEmptyEntries);
            string[] commits = lines[0].Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var brought = new List<string>();
            foreach (string path in lines[1..])
            {
                if (waiting.Remove(path[(path.LastIndexOf('/') + 1)..], out string? id))
                    brought.Add(id);
            }

            if (brought.Count > 0)
                deployments.Add(new Deployment(commits[0], commits.ElementAtOrDefault(1), [.. brought.Order(StringComparer.Ordinal)]));
        }

        return deployments;
    }
}
