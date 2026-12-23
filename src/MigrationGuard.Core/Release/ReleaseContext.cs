using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace MigrationGuard.Core.Release;

/// <summary>The release that runs on the database, as far as rules and engine need it (ADR-007).</summary>
/// <param name="Ref">The git ref as the caller named it.</param>
/// <param name="ShortSha">Abbreviated SHA of its commit.</param>
/// <param name="MigrationIds">Migrations it has. They are deployed already, so they are not analyzed.</param>
/// <param name="Notes">For the report.</param>
/// <param name="Uses">What it says about the objects that the other migrations drop or rename.</param>
internal sealed record ReleaseContext(
    string Ref,
    string ShortSha,
    IReadOnlySet<string> MigrationIds,
    IReadOnlyList<string> Notes,
    IReadOnlyDictionary<MigrationOperation, ReleaseUse> Uses)
{
    public ReleaseUse Of(MigrationOperation operation) => Uses.GetValueOrDefault(operation, ReleaseUse.NotCompared);

    /// <summary>Compares the migrations that the release does not have with its models, raw SQL and sources.</summary>
    /// <param name="gitRef">The git ref as the caller named it.</param>
    /// <param name="released">What the ref has of the migrations.</param>
    /// <param name="provider">The provider the migrations were read for.</param>
    /// <param name="migrationTypes">All migrations of the context.</param>
    /// <param name="loaded">The same, read with <see cref="ReleasedMigrations.Ids"/> as released.</param>
    /// <param name="baseline">Ids that are skipped. Those the release does not have are history.</param>
    /// <param name="readModel">Reads the model of a migration with the EF Core that scaffolded it.</param>
    /// <param name="searchTimeout">Limit for reading the sources of the release; two minutes by default.</param>
    public static ReleaseContext Create(
        string gitRef,
        ReleasedMigrations released,
        ProviderProfile provider,
        IReadOnlyList<Type> migrationTypes,
        LoadedMigrations loaded,
        IReadOnlySet<string> baseline,
        Func<Type, IReadOnlyList<ModelTable>> readModel,
        TimeSpan? searchTimeout = null)
    {
        GitCommit commit = released.Commit;
        Dictionary<string, Type> types = migrationTypes
            .DistinctBy(MigrationLoader.MigrationIdOf)
            .ToDictionary(MigrationLoader.MigrationIdOf, StringComparer.Ordinal);
        string release = $"release {gitRef} ({commit.ShortSha})";
        List<string> notes =
        [
            released.LastId is null
                ? $"{release} has none of the migrations."
                : $"{release} has {released.Ids.Count} of the migrations, the last one {released.LastId}; they were skipped.",
        ];

        string? obstacle = FindObstacle(released, provider, loaded.UnreadableId, id => readModel(types[id]), out IReadOnlyList<ModelTable> lastModel);
        if (obstacle is not null)
        {
            notes.Add($"MC0001 and MC0002 were not compared with {release}: {obstacle}.");
            return new ReleaseContext(gitRef, commit.ShortSha, released.Ids, notes, new Dictionary<MigrationOperation, ReleaseUse>());
        }

        SourceSearchResult? Search(IReadOnlyList<IReadOnlyCollection<string>> objects)
        {
            try
            {
                return SourceSearch.Find(commit, objects, released.SourceFiles, timeout: searchTimeout);
            }
            catch (TimeoutException ex)
            {
                notes.Add(
                    $"the sources of the release could not be searched, so {objects.Count} operation(s) of MC0001 and MC0002 " +
                    $"were not compared with {release}: {ex.Message.TrimEnd('.')}.");
                return null;
            }
        }

        string? ReadModelSource(string id) =>
            released.ModelFiles.Value[id].ToArray() is [var path] ? commit.Repository.ReadCheckedOutText(path) : null;

        var comparer = new ReleaseComparer(
            release,
            released.Ids,
            id => id == released.LastId ? lastModel : readModel(types[id]),
            ReadModelSource,
            id => MigrationLoader.Read(types[id], provider.ActiveProvider),
            Search);
        MigrationInfo[] unreleased = [.. loaded.Migrations.Where(migration => !released.Ids.Contains(migration.Id))];
        return new ReleaseContext(gitRef, commit.ShortSha, released.Ids, notes, comparer.Compare(unreleased, baseline));
    }

    private static string? FindObstacle(
        ReleasedMigrations released,
        ProviderProfile provider,
        string? unreadableId,
        Func<string, IReadOnlyList<ModelTable>> readModel,
        out IReadOnlyList<ModelTable> lastModel)
    {
        lastModel = [];
        // A migration can run SQL for one provider only, and without a provider that SQL is not among its operations.
        if (ProviderDetector.IsUnconfigured(provider))
            return "the database provider is not known, and a migration can run SQL for one provider only";
        if (unreadableId is not null)
            return $"the migration {unreadableId}, which the release does not have, could not be read";
        if (released.Uncertainty is not null)
            return released.Uncertainty;

        try
        {
            lastModel = readModel(released.LastId!);
            return null;
        }
        catch (Exception ex)
        {
            return $"the model of its last migration, {released.LastId}, could not be read: {ex.Message.TrimEnd('.')}";
        }
    }
}
