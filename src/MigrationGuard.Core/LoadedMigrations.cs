using MigrationGuard.Core.Release;

namespace MigrationGuard.Core;

/// <summary>
/// The migrations of a context, read for one run. History, MC0019 and the comparison with a release all ask it, so that no
/// <c>Up</c> runs and no model is built twice.
/// </summary>
internal sealed class LoadedMigrations
{
    private readonly Dictionary<string, Type> _types;
    private readonly Dictionary<string, MigrationInfo> _byId;
    private readonly Dictionary<string, Exception> _unreadable;
    private readonly Func<Type, IReadOnlyList<ModelTable>> _readModel;

    private LoadedMigrations(
        IReadOnlyList<Type> types,
        IReadOnlyList<MigrationInfo> migrations,
        IReadOnlyList<(Type Migration, Exception Error)> failures,
        Dictionary<string, Exception> unreadable,
        Func<Type, IReadOnlyList<ModelTable>> readModel)
    {
        Migrations = migrations;
        Failures = failures;
        _types = types.DistinctBy(MigrationLoader.MigrationIdOf).ToDictionary(MigrationLoader.MigrationIdOf, StringComparer.Ordinal);
        _byId = migrations.DistinctBy(migration => migration.Id).ToDictionary(migration => migration.Id, StringComparer.Ordinal);
        _unreadable = unreadable;
        _readModel = readModel;
    }

    /// <summary>All but the failures, in order. A skipped one that could not be read has no operations, which makes the
    /// history before it unknown.</summary>
    public IReadOnlyList<MigrationInfo> Migrations { get; }

    /// <summary>Those to be analyzed that could not be read.</summary>
    public IReadOnlyList<(Type Migration, Exception Error)> Failures { get; }

    public IEnumerable<string> Ids => _types.Keys;

    /// <summary>
    /// A migration that is baselined or that the release has is not judged, so one whose dependencies cannot be resolved
    /// never fails the run (ADR-002). It is read all the same, because it says what a later one starts from.
    /// </summary>
    /// <param name="baseline">Ids that are skipped.</param>
    /// <param name="releasedIds">Ids that the release has; null when there is none to compare with.</param>
    /// <param name="readModel">Reads the model of a migration or of the snapshot with the EF Core that scaffolded it.</param>
    public static LoadedMigrations Read(
        IReadOnlyList<Type> types,
        string activeProvider,
        IReadOnlySet<string> baseline,
        IReadOnlySet<string>? releasedIds,
        Func<Type, IReadOnlyList<ModelTable>> readModel)
    {
        Func<Type, IReadOnlyList<ModelTable>> readOnce = Once(readModel);
        var migrations = new List<MigrationInfo>();
        var failures = new List<(Type Migration, Exception Error)>();
        var unreadable = new Dictionary<string, Exception>(StringComparer.Ordinal);
        foreach (Type type in types)
        {
            string id = MigrationLoader.MigrationIdOf(type);
            bool isSkipped = baseline.Contains(id) || releasedIds?.Contains(id) == true;
            try
            {
                migrations.Add(isSkipped
                    ? MigrationLoader.ReadHistory(type, activeProvider, readOnce)
                    : MigrationLoader.Read(type, activeProvider, readOnce));
            }
            catch (Exception ex)
            {
                unreadable.TryAdd(id, ex);
                if (isSkipped)
                    migrations.Add(new MigrationInfo(id, [], []));
                else
                    failures.Add((type, ex));
            }
        }

        migrations.Sort((a, b) => string.CompareOrdinal(a.Id, b.Id));
        return new LoadedMigrations(types, migrations, failures, unreadable, readOnce);
    }

    public bool CanRead(string id) => !_unreadable.ContainsKey(id);

    /// <exception cref="InvalidOperationException">It could not be read.</exception>
    public MigrationInfo Get(string id) =>
        _unreadable.TryGetValue(id, out Exception? error) ? throw new InvalidOperationException(error.Message, error) : _byId[id];

    /// <summary>The model after the migration. Throws when it cannot be read.</summary>
    public IReadOnlyList<ModelTable> ModelOf(string id) => _readModel(_types[id]);

    /// <summary>The model of a type that is not one of the migrations: the snapshot. Throws when it cannot be read.</summary>
    public IReadOnlyList<ModelTable> ReadModel(Type modelSource) => _readModel(modelSource);

    /// <summary>Building the model of a large project takes long. One that cannot be read is not tried again either.</summary>
    private static Func<Type, IReadOnlyList<ModelTable>> Once(Func<Type, IReadOnlyList<ModelTable>> read)
    {
        var models = new Dictionary<Type, Lazy<IReadOnlyList<ModelTable>>>();
        return type =>
        {
            if (!models.TryGetValue(type, out Lazy<IReadOnlyList<ModelTable>>? model))
                models.Add(type, model = new Lazy<IReadOnlyList<ModelTable>>(() => read(type)));
            return model.Value;
        };
    }
}
