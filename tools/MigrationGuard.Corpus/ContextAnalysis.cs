using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using MigrationGuard.Core;
using MigrationGuard.Tool;

namespace MigrationGuard.Corpus;

/// <summary>
/// Reads the migrations of one DbContext with the tool's own pipeline and describes them. The tool keeps the
/// migrations it read to itself, so a rule that reports nothing records them.
/// </summary>
internal static partial class ContextAnalysis
{
    /// <summary>How the error starts when a rule failed: the context then has no findings, but it is not clean.</summary>
    public const string AnalysisFailed = "analysis failed";

    public static ContextResult Run(string assemblyPath, string context, string engine, string repository)
    {
        var recorder = new Recorder();
        var error = new StringWriter();
        IReadOnlySet<string> ids;
        string scratch = Directory.CreateTempSubdirectory("corpus-").FullName;
        try
        {
            string config = Path.Combine(scratch, "migrationguard.json");
            string baseline = Path.Combine(scratch, "baseline.json");
            File.WriteAllText(config, $$"""{ "provider": "{{engine}}" }""");

            ToolRunner.Run(Options(baseline: null), TextWriter.Null, error, new MigrationAnalyzer([recorder]));
            // The only command that lists the migrations that cannot be read.
            int listed = ToolRunner.Run(Options(baseline), TextWriter.Null, TextWriter.Null);
            ids = listed == 0 ? BaselineLoader.Load(baseline) : new HashSet<string>();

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
        finally
        {
            Directory.Delete(scratch, recursive: true);
        }

        List<string> errors = [.. Describe(error.ToString())];
        IReadOnlyList<MigrationInfo> migrations = recorder.Migrations;
        var files = new RepositoryPaths(repository);

        IReadOnlyList<Finding> findings = [], withLargeTables = [];
        IReadOnlyDictionary<string, int> unanalyzedSql = new Dictionary<string, int>();
        if (recorder.Provider is { } provider)
        {
            string[] tables = [.. migrations
                .SelectMany(migration => migration.UpOperations)
                .OfType<ITableMigrationOperation>()
                .Select(operation => operation.Table)
                .Where(table => table is not null)];
            try
            {
                findings = Findings(migrations, new AnalysisContext(provider), files);
                withLargeTables = Findings(migrations, new AnalysisContext(provider, tables), files);
                unanalyzedSql = migrations.ToDictionary(
                    migration => migration.Id,
                    migration => new MigrationAnalyzer([]).Analyze([migration], new AnalysisContext(provider)).UnanalyzedSqlCount);
            }
            catch (Exception ex)
            {
                // The tool ends here too. The project stays in the corpus as one it cannot analyze.
                errors.Insert(0, $"{AnalysisFailed}: {ex.GetType().Name}");
            }
        }

        return new ContextResult(
            context,
            engine,
            migrations.FirstOrDefault()?.EfCoreVersion?.ToString(),
            migrations.FirstOrDefault()?.ProviderPackageVersion?.ToString(),
            NeedsAspNetCore: false,
            errors,
            [.. ids.Except(migrations.Select(migration => migration.Id)).Order(StringComparer.Ordinal)],
            [.. migrations.Select(migration => new MigrationResult(
                migration.Id,
                migration.Location is { } location ? files.Relative(location.FilePath) : null,
                [.. migration.UpOperations.Select(operation => operation.GetType().Name)],
                unanalyzedSql.GetValueOrDefault(migration.Id)))],
            findings,
            withLargeTables);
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
            migration.EfCoreVersion))];

        return
        [
            .. MigrationAnalyzer.CreateDefault().Analyze(indexed, context).Diagnostics.Select(diagnostic =>
            {
                MigrationInfo migration = byId[diagnostic.MigrationId];
                int? operation = diagnostic.Location?.Line;
                SourceLocation? location =
                    (operation is { } index ? migration.LocationOf(migration.UpOperations[index]) : null) ?? migration.Location;
                string? file = location is null ? null : files.Relative(location.FilePath);
                return new Finding(
                    diagnostic.RuleId, diagnostic.Severity, diagnostic.MigrationId, operation, file, file is null ? null : location!.Line);
            }),
        ];
    }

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

    /// <summary>The name of a type can have any letters, and a generic one has a backtick.</summary>
    [GeneratedRegex("[^A-Za-z0-9_]", RegexOptions.CultureInvariant)]
    private static partial Regex NotInAName();

    [GeneratedRegex(@"Could not load file or assembly '(?<name>[A-Za-z0-9_.-]{1,100})", RegexOptions.CultureInvariant)]
    private static partial Regex MissingAssembly();

    private sealed class Recorder : IMigrationRule
    {
        private readonly List<MigrationInfo> _migrations = [];

        public string Id => "CORPUS";

        public IReadOnlyList<MigrationInfo> Migrations => _migrations;

        public ProviderProfile? Provider { get; private set; }

        public IEnumerable<Diagnostic> Analyze(MigrationInfo migration, AnalysisContext ctx)
        {
            _migrations.Add(migration);
            Provider = ctx.Provider;
            return [];
        }
    }
}
