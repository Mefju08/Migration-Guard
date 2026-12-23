namespace MigrationGuard.Core;

/// <summary>The migrations of a context, read for one run.</summary>
/// <param name="Migrations">All that could be read or did not have to be, in order. The latter have no operations.</param>
/// <param name="Failures">Those to be analyzed that could not be read.</param>
/// <param name="UnreadableId">The first migration that the release does not have and that could not be read, also when it is
/// not a failure.</param>
internal sealed record LoadedMigrations(
    IReadOnlyList<MigrationInfo> Migrations,
    IReadOnlyList<(Type Migration, Exception Error)> Failures,
    string? UnreadableId)
{
    /// <summary>
    /// A baselined migration is skipped entirely, so one whose dependencies cannot be resolved must not be read and never
    /// fails the run. Its id is readable from the attribute without instantiation; it flows to the analyzer as an empty
    /// MigrationInfo so it still counts toward BaselinedMigrationCount. Only the comparison with a release needs it, as
    /// history: without it the names that the release knows are uncertain (ADR-007).
    /// </summary>
    /// <param name="baseline">Ids that are skipped.</param>
    /// <param name="releasedIds">Ids that the release has; null when there is none to compare with.</param>
    public static LoadedMigrations Read(
        IReadOnlyList<Type> types, string activeProvider, IReadOnlySet<string> baseline, IReadOnlySet<string>? releasedIds)
    {
        var migrations = new List<MigrationInfo>();
        var failures = new List<(Type Migration, Exception Error)>();
        string? unreadableId = null;
        foreach (Type type in types)
        {
            string id = MigrationLoader.MigrationIdOf(type);
            bool isSkipped = baseline.Contains(id);
            if (releasedIds?.Contains(id) ?? isSkipped)
            {
                migrations.Add(new MigrationInfo(id, [], []));
                continue;
            }

            try
            {
                migrations.Add(MigrationLoader.Read(type, activeProvider));
            }
            catch (Exception ex)
            {
                unreadableId ??= id;
                if (isSkipped)
                    migrations.Add(new MigrationInfo(id, [], []));
                else
                    failures.Add((type, ex));
            }
        }

        migrations.Sort((a, b) => string.CompareOrdinal(a.Id, b.Id));
        return new LoadedMigrations(migrations, failures, unreadableId);
    }
}
