using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using MigrationGuard.Core;
using MigrationGuard.Core.Release;
using MigrationGuard.Tool;

namespace MigrationGuard.Corpus;

/// <summary>
/// Reads the migrations of one DbContext with the tool's own pipeline and describes them. The report of the tool does
/// not say which operation a finding is about, so the findings are computed here, and then they have to be the ones of
/// the released tool (<see cref="ReleasedTool"/>).
/// </summary>
internal static partial class ContextAnalysis
{
    /// <summary>How the error starts when the findings cannot be trusted: a rule failed, or the released tool reports
    /// something else. The context can then have no findings, but it is not clean.</summary>
    public const string AnalysisFailed = "analysis failed";

    public static ContextResult Run(string assemblyPath, string context, string engine, string repository)
    {
        string scratch = Directory.CreateTempSubdirectory("corpus-").FullName;
        try
        {
            return Run(assemblyPath, context, engine, repository, scratch);
        }
        finally
        {
            Directory.Delete(scratch, recursive: true);
        }
    }

    private static ContextResult Run(string assemblyPath, string context, string engine, string repository, string scratch)
    {
        IReadOnlyList<RunConfiguration> configurations = RunConfiguration.Of(engine);
        string baseline = Path.Combine(scratch, "baseline.json");
        string config = Path.Combine(scratch, "migrationguard.json");
        string defaults = configurations[0].ToJson([]);
        File.WriteAllText(config, defaults);

        var recorder = new Recorder();
        var error = new StringWriter();
        ToolRunner.Run(Options(baseline: null), TextWriter.Null, error, new MigrationAnalyzer([recorder]));
        // The only command that lists the migrations that cannot be read.
        int listed = ToolRunner.Run(Options(baseline), TextWriter.Null, TextWriter.Null);
        IReadOnlySet<string> ids = listed == 0 ? BaselineLoader.Load(baseline) : new HashSet<string>();

        var errors = new List<string>(Describe(error.ToString()));
        IReadOnlyList<MigrationInfo> migrations = recorder.Migrations;
        string[] tables = [.. migrations
            .SelectMany(migration => migration.UpOperations)
            .Select(operation => OperationShape.TableOf(operation)?.Name)
            .OfType<string>()];
        string[] unreadable = [.. ids.Except(migrations.Select(migration => migration.Id)).Order(StringComparer.Ordinal)];
        bool everythingRead = errors.Count == 0 && unreadable.Length == 0;
        var files = new RepositoryPaths(repository);

        var runs = new List<RunResult>();
        foreach (RunConfiguration configuration in configurations)
        {
            string json = configuration.ToJson(tables);
            File.WriteAllText(config, json);

            IReadOnlyList<Finding> findings = [];
            try
            {
                findings = Findings(migrations, ConfigLoader.Parse(json).CreateContext().With(null, recorder.LeftBehind), files);
            }
            catch (Exception ex)
            {
                // The tool ends here too. The project stays in the corpus as one it cannot analyze.
                errors.Insert(0, $"{AnalysisFailed}: {ex.GetType().Name}");
            }

            runs.Add(new RunResult(configuration.Edition, configuration.LargeTables, findings));
            ReleasedTool released = ReleasedTool.Run(assemblyPath, context, config, repository);
            if (!IsSame(released, findings, everythingRead))
                errors.Insert(0, $"{AnalysisFailed}: the released tool reports something else");
            errors.AddRange(Describe(released.Error).Except(errors));
        }

        ReleaseResult release = ReleaseResult.None;
        if (migrations.Count > 0)
        {
            try
            {
                release = ReleaseAnalysis.Run(assemblyPath, context, engine, repository, scratch, runs[0].Findings, out bool differs);
                if (differs)
                    errors.Insert(0, $"{AnalysisFailed}: the released tool compares a release in another way");
            }
            catch (Exception ex)
            {
                Exception cause = ex is AggregateException { InnerException: { } inner } ? inner : ex;
                errors.Insert(0, $"{AnalysisFailed}: release, {NameOf(cause)}");
            }
        }

        AnalysisContext withoutRules = ConfigLoader.Parse(defaults).CreateContext();
        return new ContextResult(
            context,
            engine,
            migrations.FirstOrDefault()?.EfCoreVersion?.ToString(),
            migrations.FirstOrDefault()?.ProviderPackageVersion?.ToString(),
            [.. errors.Distinct().Take(ResultCheck.MaxErrors)],
            unreadable,
            [.. migrations.Select(migration => new MigrationResult(
                migration.Id,
                migration.Location is { } location ? files.Relative(location.FilePath) : null,
                [.. migration.UpOperations.Select(operation => operation.GetType().Name)],
                new MigrationAnalyzer([]).Analyze([migration], withoutRules).UnanalyzedSqlCount,
                Ops.WithExistingTables(migration.UpOperations).Where(o => !o.OnExistingTable).Sum(o => o.ExistingParents.Length)))],
            runs,
            release);

        RunOptions Options(string? baseline) => new()
        {
            AssemblyPath = assemblyPath,
            ContextName = context,
            ConfigPath = config,
            Format = "sarif", // the failures go to the error output
            WriteBaselinePath = baseline,
            WorkingDirectory = repository,
        };
    }

    private static bool IsSame(ReleasedTool released, IReadOnlyList<Finding> findings, bool everythingRead)
    {
        int exitCode = !everythingRead ? 2 : findings.Any(finding => finding.Severity == Severity.Error) ? 1 : 0;
        return released.ExitCode == exitCode
            && released.Findings.SequenceEqual(findings.Select(f => (f.Rule, f.Severity, f.Migration, f.File, f.Line)));
    }

    /// <summary>
    /// The findings of the released rules. A diagnostic says only which line it is about, and one line can add many
    /// operations, so the rules get the index of the operation in place of the line.
    /// </summary>
    private static IReadOnlyList<Finding> Findings(
        IReadOnlyList<MigrationInfo> migrations, AnalysisContext context, RepositoryPaths files)
    {
        Dictionary<string, MigrationInfo> byId = migrations.ToDictionary(migration => migration.Id);
        MigrationInfo[] indexed = [.. migrations.Select(migration => new MigrationInfo(
            migration.Id,
            migration.UpOperations,
            migration.DownOperations,
            migration.Suppressions,
            migration.ProviderPackageVersion,
            location: null,
            migration.UpOperations
                .Select((operation, index) => (operation, index))
                .DistinctBy(o => o.operation)
                .ToDictionary(o => o.operation, o => new SourceLocation("", o.index)),
            migration.EfCoreVersion)
        {
            ReadTargetModel = migration.ReadTargetModel,
        })];

        return
        [
            .. MigrationAnalyzer.CreateDefault().Analyze(indexed, context).Diagnostics.Select(diagnostic =>
            {
                MigrationInfo migration = byId[diagnostic.MigrationId];
                return Describe(diagnostic, migration, diagnostic.Location?.Line, context, files);
            }),
        ];
    }

    /// <param name="operation">The index of the operation that the finding is about.</param>
    public static Finding Describe(
        Diagnostic diagnostic, MigrationInfo migration, int? operation, AnalysisContext context, RepositoryPaths files)
    {
        SourceLocation? location =
            (operation is { } index ? migration.LocationOf(migration.UpOperations[index]) : null) ?? migration.Location;
        string? file = location is null ? null : files.Relative(location.FilePath);
        return new Finding(
            diagnostic.RuleId, diagnostic.Severity, diagnostic.MigrationId, operation,
            OperationShape.Of(diagnostic, migration, operation, context),
            file, file is null ? null : location!.Line);
    }

    /// <summary>The kind of an exception. The name of a type can have any letters, and a generic one has a backtick.</summary>
    public static string NameOf(Exception exception) => NotInAName().Replace(exception.GetType().Name, "_");

    /// <summary>The kind of every failure and the assemblies it names. The rest of the text can be other people's code.</summary>
    private static IEnumerable<string> Describe(string error)
    {
        IEnumerable<string> failures = Failure().Matches(error).Select(match =>
            match.Groups["exception"] is { Success: true } exception ? $"could not analyze: {NotInAName().Replace(exception.Value, "_")}"
            : match.Groups["context"].Success ? "DbContext not found"
            : match.Groups["message"].Value.Trim());
        IEnumerable<string> missing = MissingAssembly().Matches(error).Select(match => $"missing assembly {match.Groups["name"].Value}");
        return failures.Concat(missing).Distinct();
    }

    [GeneratedRegex(
        @"^(could not analyze: [^:\r\n]+: (?<exception>[^:\r\n]{1,100}):|migration-check error: ((?<context>DbContext '.*' not found)|(?<message>[A-Za-z ]+)))",
        RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex Failure();

    [GeneratedRegex("[^A-Za-z0-9_]", RegexOptions.CultureInvariant)]
    private static partial Regex NotInAName();

    [GeneratedRegex(@"Could not load file or assembly '(?<name>[A-Za-z0-9_.-]{1,100})", RegexOptions.CultureInvariant)]
    private static partial Regex MissingAssembly();

    private sealed class Recorder : IMigrationRule
    {
        private readonly List<MigrationInfo> _migrations = [];

        public string Id => "CORPUS";

        public IReadOnlyList<MigrationInfo> Migrations => _migrations;

        /// <summary>It is the same for every edition and with large tables.</summary>
        public ColumnsLeftBehind? LeftBehind { get; private set; }

        public IEnumerable<Diagnostic> Analyze(MigrationInfo migration, AnalysisContext ctx)
        {
            _migrations.Add(migration);
            LeftBehind = ctx.LeftBehind;
            return [];
        }
    }
}
