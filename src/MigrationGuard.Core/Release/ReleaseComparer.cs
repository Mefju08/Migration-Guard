using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace MigrationGuard.Core.Release;

/// <summary>
/// Decides what a release says about the columns and tables that later migrations drop or rename (ADR-007). It works on
/// plain data, so the caller decides where models, migrations and sources come from.
/// </summary>
/// <param name="release">How the release is called in a sentence, e.g. <c>release v4.2 (abc1234)</c>.</param>
/// <param name="releasedIds">Migrations of the release. The model of the last one has to be readable.</param>
/// <param name="readModel">Model of a released migration. Throws when it cannot be read.</param>
/// <param name="readModelSource">C# source of a model, which is much faster to search than the model is to build; null when it
/// is not known.</param>
/// <param name="readMigration">Operations of a released migration. Throws when they cannot be read.</param>
/// <param name="searchSources">Searches the sources of the release, once for all objects; null when that did not work.</param>
internal sealed class ReleaseComparer(
    string release,
    IEnumerable<string> releasedIds,
    Func<string, IReadOnlyList<ModelTable>> readModel,
    Func<string, string?> readModelSource,
    Func<string, MigrationInfo> readMigration,
    Func<IReadOnlyList<IReadOnlyCollection<string>>, SourceSearchResult?> searchSources)
{
    private const int MaxPlaces = 3;

    private readonly string[] _latestFirst = [.. releasedIds.OrderDescending(StringComparer.Ordinal)];
    private readonly Dictionary<string, IReadOnlyList<ModelTable>?> _models = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string?> _modelSources = new(StringComparer.Ordinal);
    private readonly Dictionary<string, MigrationInfo?> _migrations = new(StringComparer.Ordinal);

    /// <param name="unreleased">Every migration the release does not have, in order.</param>
    /// <param name="skippedIds">Those of them that are only history: their operations are not judged.</param>
    public IReadOnlyDictionary<MigrationOperation, ReleaseUse> Compare(
        IReadOnlyList<MigrationInfo> unreleased, IReadOnlySet<string> skippedIds)
    {
        var uses = new Dictionary<MigrationOperation, ReleaseUse>();
        var unmapped = new List<UnmappedObject>();
        var earlier = new List<(string MigrationId, MigrationOperation Operation)>();
        foreach (MigrationInfo migration in unreleased)
        {
            foreach (MigrationOperation operation in migration.UpOperations)
            {
                if (!skippedIds.Contains(migration.Id) && DatabaseObject.TakenAwayBy(operation) is { } target)
                {
                    NamesInRelease names = TraceBack(target, earlier);
                    if (FindInLastModel(target, names) is { } mapped)
                    {
                        uses.Add(operation, mapped);
                    }
                    else
                    {
                        PastModel? past = FindInHistory(names.Existing);
                        if (past is null && names.CreatedBy is null)
                            uses.Add(operation, new ReleaseUse(
                                ReleaseVerdict.NeverMapped,
                                $"No model up to {release} maps it, so the models do not tell whether it is used."));
                        else
                            unmapped.Add(Describe(operation, names, past));
                    }
                }

                earlier.Add((migration.Id, operation));
            }
        }

        if (unmapped.Count > 0)
            SearchFor(unmapped, uses);
        return uses;
    }

    /// <summary>Undoes the operations that run before the one with the target, back to the release.</summary>
    private static NamesInRelease TraceBack(
        DatabaseObject target, List<(string MigrationId, MigrationOperation Operation)> earlier)
    {
        HashSet<DatabaseObject> names = [target];
        HashSet<DatabaseObject> created = [];
        string? createdBy = null;
        for (int i = earlier.Count - 1; i >= 0 && names.Count > 0; i--)
        {
            HashSet<DatabaseObject> before = [];
            foreach (DatabaseObject name in names)
            {
                before.UnionWith(name.Before(earlier[i].Operation, out bool isCreated));
                if (isCreated)
                {
                    created.Add(name);
                    createdBy ??= earlier[i].MigrationId;
                }
            }

            names = before;
        }

        return new NamesInRelease(names, created, createdBy);
    }

    private ReleaseUse? FindInLastModel(DatabaseObject target, NamesInRelease names)
    {
        IReadOnlyList<ModelTable> model = ModelOf(_latestFirst[0])
            ?? throw new InvalidOperationException($"the model of {_latestFirst[0]} cannot be read");
        // A name that was created only later can still be one the release uses for something else.
        foreach (DatabaseObject name in names.Existing.Concat(names.Created))
        {
            if (name.FindNames(model).Count > 0)
                return new ReleaseUse(
                    ReleaseVerdict.StillMapped,
                    $"{Sentence(release)} still maps it{(name.MayBe(target) ? "" : $" as {name}")}.");
        }

        return null;
    }

    private UnmappedObject Describe(MigrationOperation operation, NamesInRelease names, PastModel? past)
    {
        string[] inDatabase =
        [
            .. names.Existing.Concat(names.Created).Concat(past?.Names ?? Enumerable.Empty<DatabaseObject>())
                .Select(name => name.Column ?? name.Table)
                .Distinct(StringComparer.OrdinalIgnoreCase),
        ];
        return new UnmappedObject(
            operation,
            inDatabase,
            [.. inDatabase.Concat(past?.InModel ?? []).Distinct(StringComparer.OrdinalIgnoreCase)],
            past is not null
                ? $"{Sentence(release)} has not mapped it since {past.Since}, and nothing in it mentions the name."
                : $"{Sentence(release)} does not know it: {names.CreatedBy} adds it later, and nothing in the release mentions the name.");
    }

    /// <summary>
    /// The last released model that maps the object, found by going back from the release, and the first readable one
    /// after it. Older renames are undone on the way. Null when no model maps it since it was created.
    /// </summary>
    private PastModel? FindInHistory(IReadOnlySet<DatabaseObject> existing)
    {
        HashSet<DatabaseObject> names = [.. existing];
        string since = _latestFirst[0];
        foreach (string id in _latestFirst)
        {
            if (!MayMap(id, names))
            {
                since = id;
            }
            // Passed over when it cannot be read: an older one may still know the object.
            else if (ModelOf(id) is { } model)
            {
                string[] inModel = [.. names.SelectMany(name => name.FindNames(model))];
                if (inModel.Length > 0)
                    return new PastModel(since, names, inModel);
                since = id;
            }

            foreach (MigrationOperation operation in Enumerable.Reverse(MigrationOf(id)?.UpOperations ?? []))
                names = [.. names.SelectMany(name => name.Before(operation, out _))];
            if (names.Count == 0)
                break;
        }

        return null;
    }

    /// <summary>False when the source of the model does not have the names, so that building it can be left out.</summary>
    private bool MayMap(string id, IEnumerable<DatabaseObject> names) =>
        Remember(_modelSources, id, readModelSource) is not { } source
        || names.Any(name => MayHave(source, name.Table) && (name.Column is null || MayHave(source, name.Column)));

    /// <summary>
    /// EF Core does not write a name that it derives itself: the column Address_Street comes from the property Street of the
    /// navigation Address. Both end a string there, unless the name was shortened or needs an escape in C#.
    /// </summary>
    private static bool MayHave(string modelSource, string name)
    {
        if (!name.All(c => char.IsLetterOrDigit(c) || c == '_') || EndsAString(name))
            return true;

        int last = name.LastIndexOf('_');
        return last >= 0
            && EndsAString(name[(last + 1)..])
            && Enumerable.Range(1, last).Any(i => name[i] == '_' && EndsAString(name[..i]));

        bool EndsAString(string part) => modelSource.Contains(part + "\"", StringComparison.OrdinalIgnoreCase);
    }

    private void SearchFor(List<UnmappedObject> unmapped, Dictionary<MigrationOperation, ReleaseUse> uses)
    {
        if (searchSources([.. unmapped.Select(item => item.NamesInSources)]) is not { } found)
            return;

        (string Id, MigrationInfo? Migration)[] released = [.. Enumerable.Reverse(_latestFirst).Select(id => (id, MigrationOf(id)))];
        string[] unread =
        [
            .. found.UnreadFiles,
            .. released.Where(entry => entry.Migration is null).Select(entry => $"the migration {entry.Id}"),
            // What such an operation runs is known only to the project or package that defines it.
            .. from entry in released
               from operation in entry.Migration?.UpOperations ?? []
               let type = operation.GetType()
               where type.Assembly != typeof(MigrationOperation).Assembly
               select $"{type.Name} in {entry.Id}",
        ];
        foreach ((UnmappedObject item, SourceMentions mentions) in unmapped.Zip(found.Mentions))
        {
            string[] rawSql =
            [
                .. from entry in released
                   where entry.Migration?.UpOperations.OfType<SqlOperation>()
                       .Any(sql => RawSqlSearch.MayLeaveUseOf(sql, item.NamesInDatabase)) == true
                   select $"the raw SQL of {entry.Id}",
            ];
            var doubts = new List<string>();
            if (mentions.Count + rawSql.Length > 0)
                doubts.Add("the release still mentions it: " + List(
                    [.. mentions.First.Select(place => $"{place.FilePath}:{place.Line}"), .. rawSql], mentions.Count + rawSql.Length));
            if (unread.Length > 0)
                doubts.Add("not everything could be searched for it: " + List(unread, unread.Length));

            uses.Add(item.Operation, doubts.Count == 0
                ? new ReleaseUse(ReleaseVerdict.NotUsed, item.Explanation)
                : new ReleaseUse(
                    ReleaseVerdict.Unconfirmed, $"The model of {release} does not map it, but {string.Join("; ", doubts)}."));
        }
    }

    private static string List(string[] places, int count)
    {
        string shown = string.Join(", ", places.Take(MaxPlaces));
        int more = count - Math.Min(places.Length, MaxPlaces);
        return more == 0 ? shown : $"{shown} and {more} more {(more == 1 ? "place" : "places")}";
    }

    private static string Sentence(string text) => char.ToUpperInvariant(text[0]) + text[1..];

    private IReadOnlyList<ModelTable>? ModelOf(string id) => Remember(_models, id, readModel);

    private MigrationInfo? MigrationOf(string id) => Remember(_migrations, id, readMigration);

    /// <summary>Null for what cannot be read: the code of old migrations may need what is no longer there.</summary>
    private static T? Remember<T>(Dictionary<string, T?> known, string id, Func<string, T?> read) where T : class
    {
        if (known.TryGetValue(id, out T? value))
            return value;

        try
        {
            value = read(id);
        }
        catch (Exception)
        {
            value = null;
        }

        known.Add(id, value);
        return value;
    }

    /// <param name="Existing">Names the object may have in the release.</param>
    /// <param name="Created">Names under which a later migration creates it, or something that may be it.</param>
    /// <param name="CreatedBy">The last such migration.</param>
    private sealed record NamesInRelease(IReadOnlySet<DatabaseObject> Existing, IReadOnlySet<DatabaseObject> Created, string? CreatedBy);

    /// <param name="Since">The first readable model after it.</param>
    /// <param name="Names">What the object was called then.</param>
    /// <param name="InModel">The same with the names of properties or entities.</param>
    private sealed record PastModel(string Since, IReadOnlySet<DatabaseObject> Names, IReadOnlyList<string> InModel);

    /// <param name="NamesInDatabase">All that raw SQL can know.</param>
    /// <param name="NamesInSources">Also those of properties and entities.</param>
    /// <param name="Explanation">For the case that nothing mentions it.</param>
    private sealed record UnmappedObject(
        MigrationOperation Operation,
        IReadOnlyCollection<string> NamesInDatabase,
        IReadOnlyCollection<string> NamesInSources,
        string Explanation);
}
