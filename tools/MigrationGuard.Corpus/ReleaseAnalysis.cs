using System.Globalization;
using System.Reflection;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using MigrationGuard.Core;
using MigrationGuard.Core.Release;
using MigrationGuard.Tool;

namespace MigrationGuard.Corpus;

/// <summary>
/// Compares every migration of a DbContext with the version that ran before it, as <c>--release-ref</c> does, and looks for
/// the columns that MC0019 would have reported on the day of the migration. The code is the one of the tool. It is loaded
/// once for all deployments, and every comparison then has to be the one of the released tool (<see cref="ReleasedTool"/>).
/// </summary>
internal sealed partial class ReleaseAnalysis
{
    private readonly string _assemblyPath;
    private readonly string _context;
    private readonly string _engine;
    private readonly string _repositoryPath;
    private readonly string _scratch;
    private readonly GitRepository _repository;
    private readonly AnalysisContext _defaults;
    private readonly LoadedMigrations _loaded;
    private readonly RepositoryPaths _files;
    private readonly ILookup<string, Finding> _findings;

    private ReleaseAnalysis(
        string assemblyPath, string context, string engine, string repository, string scratch, IReadOnlyList<Finding> findings)
    {
        (_assemblyPath, _context, _engine, _repositoryPath, _scratch) = (assemblyPath, context, engine, repository, scratch);
        _repository = new GitRepository(repository, Environment.GetEnvironmentVariable("PATH"), "the corpus");
        _defaults = ConfigLoader.Parse(RunConfiguration.Of(engine)[0].ToJson([])).CreateContext();
        _files = new RepositoryPaths(repository);
        _findings = findings.ToLookup(finding => finding.Migration);

        var loadContext = new MigrationsLoadContext(assemblyPath);
        Assembly assembly = loadContext.LoadFromAssemblyPath(assemblyPath);
        Type contextType = ToolRunner.ResolveContextType(assembly, loadContext, context, out _)
            ?? throw new InvalidOperationException("DbContext not found");
        var models = new ReleaseModelLoadContext(loadContext);
        _loaded = LoadedMigrations.Read(
            MigrationLoader.DiscoverMigrationTypes(assembly, contextType), _defaults.Provider.ActiveProvider,
            new HashSet<string>(), releasedIds: null, type => models.Read(type.FullName!));
    }

    /// <param name="findings">Those of the run with the default configuration.</param>
    /// <param name="scratch">A directory for files of the analysis.</param>
    /// <param name="differs">The released tool said something else about one of the deployments.</param>
    public static ReleaseResult Run(
        string assemblyPath, string context, string engine, string repository, string scratch, IReadOnlyList<Finding> findings,
        out bool differs)
    {
        var analysis = new ReleaseAnalysis(assemblyPath, context, engine, repository, scratch, findings);
        string[] errors = [.. analysis._loaded.Ids.Select(analysis.ModelError).OfType<string>()];

        // From here on every model and every migration is known, so nothing shared changes any more.
        (DeploymentResult Result, bool Differs)[] deployments =
        [
            .. Deployment.Of(analysis._repository, analysis._loaded.Ids)
                .AsParallel().AsOrdered().Select(analysis.Judge),
        ];
        differs = deployments.Any(deployment => deployment.Differs);
        return new ReleaseResult(
            analysis._loaded.Ids.Count() - errors.Length,
            [.. errors.Distinct().Order(StringComparer.Ordinal)],
            [.. deployments.Select(deployment => deployment.Result)]);
    }

    private string? ModelError(string id)
    {
        try
        {
            _ = _loaded.ModelOf(id);
            return null;
        }
        catch (Exception ex)
        {
            Exception cause = ex is TargetInvocationException { InnerException: { } inner } ? inner : ex;
            return ContextAnalysis.NameOf(cause);
        }
    }

    private (DeploymentResult Result, bool Differs) Judge(Deployment deployment)
    {
        Finding[] findings = [.. deployment.Migrations.SelectMany(id => _findings[id]).Where(finding => finding.Operation is not null)];
        Finding[] takenAway = [.. findings.Where(finding => finding.Rule is RuleIds.MC0001 or RuleIds.MC0002)];

        (ReleasedMigrations? before, Obstacle? obstacle) = Read(deployment.Before);
        IReadOnlyList<UseResult> drops = Compare(takenAway, NotCompared);
        int nullable = 0;
        if (before is not null && obstacle is null)
        {
            var others = _loaded.Ids.Except(deployment.Migrations).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var release = ReleaseContext.Create(deployment.Before!, before, _defaults.Provider, _loaded, others);
            drops = Compare(takenAway, release.Of);
            IReadOnlyList<ModelTable> model = _loaded.ModelOf(before.LastId!);
            nullable = findings.Count(finding =>
                finding.Rule == RuleIds.MC0004 && OperationOf(finding) is AlterColumnOperation alter && MayWriteNull(alter, model));
        }

        (ReleasedMigrations? after, Obstacle? obstacleAfter) = Read(deployment.Commit);
        IReadOnlyList<UseResult> deferred = [];
        IReadOnlyList<Finding> leftBehind = [];
        int notJudged = 0;
        if (after is not null && obstacleAfter is null)
        {
            deferred = Defer(after, [.. takenAway.Where(finding => finding.Rule == RuleIds.MC0001)]);
            (leftBehind, notJudged) = FindLeftBehind(after, deployment.Migrations);
        }

        return (
            new DeploymentResult(
                deployment.Commit, deployment.Migrations, obstacle, drops, obstacleAfter, deferred, leftBehind, notJudged, nullable),
            takenAway.Length > 0 && deployment.Before is not null && !IsSame(deployment, drops));

        static ReleaseUse NotCompared(MigrationOperation operation) => ReleaseUse.NotCompared;
    }

    private (ReleasedMigrations? Released, Obstacle? Obstacle) Read(string? commit)
    {
        if (commit is null)
            return (null, Obstacle.FirstCommit);

        var released = ReleasedMigrations.Read(_repository.Resolve(commit), _context, [.. _loaded.Ids]);
        Obstacle? obstacle = released.Uncertainty is { } reason ? ObstacleOf(reason)
            : ModelError(released.LastId!) is not null || !_loaded.Ids.All(_loaded.CanRead) ? Corpus.Obstacle.Unreadable
            : null;
        return (released, obstacle);
    }

    /// <summary>The text of the tool has names of the project.</summary>
    public static Obstacle ObstacleOf(string reason) => reason switch
    {
        _ when reason.StartsWith("the release has no migration of", StringComparison.Ordinal) => Obstacle.NoMigrations,
        _ when reason.StartsWith("the model snapshot of", StringComparison.Ordinal) => Obstacle.SnapshotDiffers,
        _ when reason.StartsWith("the checkout has", StringComparison.Ordinal) => Obstacle.ModelFiles,
        _ when reason.StartsWith("the release has the file", StringComparison.Ordinal) => Obstacle.Unreadable,
        _ when reason.Contains("model snapshot", StringComparison.Ordinal) => Obstacle.Snapshots,
        _ => Obstacle.Other,
    };

    /// <summary>The release is the commit, but its migrations do not have the drops yet. Its code and its model do not use
    /// the objects any more, unless something was forgotten.</summary>
    private IReadOnlyList<UseResult> Defer(ReleasedMigrations after, Finding[] drops)
    {
        if (drops.Length == 0)
            return [];

        MigrationOperation[] operations = [.. drops.Select(OperationOf)];
        SourceSearchResult? Search(IReadOnlyList<IReadOnlyCollection<string>> objects)
        {
            try
            {
                return SourceSearch.Find(after.Commit, objects, after.SourceFiles);
            }
            catch (TimeoutException)
            {
                return null;
            }
        }

        var comparer = new ReleaseComparer(
            "the release",
            after.Ids,
            _loaded.ModelOf,
            _ => null,
            id => _loaded.Get(id) is var migration && migration.UpOperations.Any(operations.Contains)
                ? new MigrationInfo(id, [.. migration.UpOperations.Except(operations)], [])
                : migration,
            Search);
        IReadOnlyDictionary<MigrationOperation, ReleaseUse> uses =
            comparer.Compare([new MigrationInfo("deferred", operations, [])], new HashSet<string>());
        return Compare(drops, operation => uses.GetValueOrDefault(operation, ReleaseUse.NotCompared));
    }

    private (IReadOnlyList<Finding> Findings, int NotJudged) FindLeftBehind(ReleasedMigrations after, IReadOnlyList<string> migrations)
    {
        MigrationInfo[] judged = [.. migrations.Where(after.Ids.Contains).Select(_loaded.Get)];
        ColumnsLeftBehind found = new LeftBehindFinder(
            _defaults.Provider, after.Ids, judged, () => _loaded.ModelOf(after.LastId!), _loaded.ModelOf, _loaded.Get).Find();
        AnalysisContext context = _defaults.With(null, found);
        var rule = new RequiredColumnLeftBehindRule();
        return (
            [
                .. from migration in judged
                   from diagnostic in rule.Analyze(migration, context)
                   select ContextAnalysis.Describe(diagnostic, migration, IndexOf(migration, diagnostic, found), context, _files),
            ],
            found.Notes.Count);
    }

    /// <summary>The operation that made the column nullable.</summary>
    private static int? IndexOf(MigrationInfo migration, Diagnostic diagnostic, ColumnsLeftBehind found)
    {
        MigrationOperation? operation = found.Columns
            .FirstOrDefault(column => column.MigrationId == migration.Id
                && diagnostic.Message.Contains($"\"{column.Column}\" of \"{column.Table}\"", StringComparison.Ordinal))
            ?.MadeNullableBy;
        int index = operation is null ? -1 : migration.UpOperations.ToList().IndexOf(operation);
        return index < 0 ? null : index;
    }

    /// <summary>The model of the release maps the column and lets it be <c>NULL</c>.</summary>
    public static bool MayWriteNull(AlterColumnOperation alter, IReadOnlyList<ModelTable> model)
    {
        var column = new DatabaseObject(alter.Schema, alter.Table, alter.Name);
        return model.Any(table => table.Columns.Any(mapped =>
            !mapped.IsRequired && column.MayBe(new DatabaseObject(table.Schema, table.Name, mapped.Name))));
    }

    private MigrationOperation OperationOf(Finding finding) => _loaded.Get(finding.Migration).UpOperations[finding.Operation!.Value];

    private IReadOnlyList<UseResult> Compare(IEnumerable<Finding> findings, Func<MigrationOperation, ReleaseUse> useOf) =>
    [
        .. findings.Select(finding => Describe(finding.Rule, finding.Migration, finding.Operation!.Value, useOf(OperationOf(finding)))),
    ];

    /// <summary>What the explanation of the tool says, without the names of columns and tables in it.</summary>
    public static UseResult Describe(string rule, string migration, int operation, ReleaseUse use)
    {
        if (use.Verdict != ReleaseVerdict.Unconfirmed)
            return new UseResult(rule, migration, operation, use.Verdict, 0, [], false);

        Match mentions = Mentions().Match(use.Explanation);
        string[] shown = mentions.Success ? mentions.Groups["shown"].Value.Split(", ") : [];
        int more = mentions.Groups["more"].Success ? int.Parse(mentions.Groups["more"].Value, CultureInfo.InvariantCulture) : 0;
        Place[] places =
        [
            .. shown.Select(place => PlaceOf().Match(place)).Where(match => match.Success).Select(match =>
                new Place(match.Groups["file"].Value, int.Parse(match.Groups["line"].Value, CultureInfo.InvariantCulture))),
        ];
        return new UseResult(
            rule, migration, operation, use.Verdict, shown.Length + more,
            [.. places.Where(place => ResultCheck.IsFile(place.File))],
            use.Explanation.Contains("not everything could be searched", StringComparison.Ordinal));
    }

    /// <summary>The tool, started like a user starts it, with the migrations of the other deployments in the baseline.</summary>
    private bool IsSame(Deployment deployment, IReadOnlyList<UseResult> drops)
    {
        string baseline = Path.Combine(_scratch, $"{deployment.Commit}.baseline.json");
        string config = Path.Combine(_scratch, $"{deployment.Commit}.config.json");
        File.WriteAllText(baseline, BaselineWriter.Render([.. _loaded.Ids.Except(deployment.Migrations)]));
        JsonNode settings = JsonNode.Parse(RunConfiguration.Of(_engine)[0].ToJson([]))!;
        settings["baseline"] = baseline;
        File.WriteAllText(config, settings.ToJsonString());

        ReleasedTool released = ReleasedTool.Run(_assemblyPath, _context, config, _repositoryPath, deployment.Before);
        var expected = drops
            .Where(drop => drop.Verdict != ReleaseVerdict.NotUsed)
            .Select(drop => (drop.Rule, drop.Verdict == ReleaseVerdict.Unconfirmed ? Severity.Warning : Severity.Error, drop.Migration));
        var actual = released.Findings
            .Where(finding => finding.Rule is RuleIds.MC0001 or RuleIds.MC0002)
            .Select(finding => (finding.Rule, finding.Severity, finding.Migration));
        return expected.Order().SequenceEqual(actual.Order());
    }

    /// <summary>Paths of files can have spaces and commas, but such a path is not in the result anyway.</summary>
    [GeneratedRegex(@"the release still mentions it: (?<shown>.*?)( and (?<more>[0-9]+) more places?)?(; not everything could be searched|\.\z)", RegexOptions.CultureInvariant | RegexOptions.Singleline)]
    private static partial Regex Mentions();

    [GeneratedRegex(@"\A(?<file>.+):(?<line>[0-9]{1,9})\z", RegexOptions.CultureInvariant)]
    private static partial Regex PlaceOf();
}
