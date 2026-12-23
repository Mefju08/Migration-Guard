using System.Text.Json;
using System.Text.RegularExpressions;
using MigrationGuard.Core;

namespace MigrationGuard.Corpus;

/// <summary>
/// Reads a result that code we do not trust could have written. Accepts only what the runner writes, with texts that
/// mean nothing in Markdown, HTML, a path or a log of GitHub Actions. A message says what is wrong but never
/// repeats the text, because it ends up in such a log.
/// </summary>
internal static partial class ResultCheck
{
    /// <summary>Errors are printed, and GitHub drops a summary of more than 1 MiB with the numbers of every project.</summary>
    public const int MaxErrors = 50;

    /// <summary>Far more than a migration has.</summary>
    private const int MaxForeignKeys = 10_000;

    /// <summary>More than any count about one deployment, such as the lines that mention a name.</summary>
    private const int MaxCount = 10_000_000;

    public static ProjectResult Read(string json, CorpusProject project)
    {
        ProjectResult result = Parse<ProjectResult>(json);
        Require(result.Version == ProjectResult.CurrentVersion, "version");

        CorpusContext[] expected = [.. project.Targets.SelectMany(target => target.Contexts)];
        Require(result.Contexts.Count == expected.Length, "number of contexts");
        foreach ((ContextResult? context, CorpusContext wanted) in result.Contexts.Zip(expected))
        {
            Require(context is not null, "context");
            Require(context.Context == wanted.Name && context.Engine == wanted.Engine, "name of a context");
            Check(context);
        }

        return result;
    }

    /// <summary>corpus/run/sandbox.sh has the same limit, but it runs on the machine that ran the code.</summary>
    public static string ReadFile(string path)
    {
        Require(new FileInfo(path).Length <= 20_000_000, "size of a file");
        return File.ReadAllText(path);
    }

    /// <summary>Any reason not to accept the text becomes one exception without its content.</summary>
    public static T Parse<T>(string json) where T : class
    {
        try
        {
            return JsonSerializer.Deserialize<T>(json, CorpusJson.Options) ?? throw new FormatException("null instead of a result");
        }
        catch (JsonException)
        {
            // Not even as the inner exception: its text has the names of unknown properties.
            throw new FormatException("the JSON does not have the expected form");
        }
    }

    public static void Require([System.Diagnostics.CodeAnalysis.DoesNotReturnIf(false)] bool condition, string what)
    {
        if (!condition)
            throw new FormatException($"unexpected value: {what}");
    }

    private static void Check(ContextResult context)
    {
        Require(context.EfCore is null || VersionNumber().IsMatch(context.EfCore), "version of EF Core");
        Require(context.Provider is null || VersionNumber().IsMatch(context.Provider), "version of the provider");
        Require(context.Errors.Count <= MaxErrors, "number of errors");
        Require(context.Errors.All(error => error is not null && ErrorText().IsMatch(error)), "error");
        Require(context.Unreadable.All(id => id is not null && MigrationId().IsMatch(id)), "unreadable migration");

        var operations = new Dictionary<string, int>();
        foreach (MigrationResult? migration in context.Migrations)
        {
            Require(migration is not null && MigrationId().IsMatch(migration.Id), "id of a migration");
            Require(operations.TryAdd(migration.Id, migration.Operations.Count), "repeated migration");
            Require(IsFile(migration.File), "file of a migration");
            Require(migration.Operations.All(kind => kind is not null && TypeName().IsMatch(kind)), "kind of an operation");
            Require(migration.UnanalyzedSql >= 0 && migration.UnanalyzedSql <= migration.Operations.Count, "number of raw SQL operations");
            Require(migration.ForeignKeysOfNewTables is >= 0 and <= MaxForeignKeys, "number of foreign keys");
        }

        IReadOnlyList<RunConfiguration> configurations = RunConfiguration.Of(context.Engine);
        Require(context.Runs.Count == configurations.Count, "number of runs");
        foreach ((RunResult? run, RunConfiguration wanted) in context.Runs.Zip(configurations))
        {
            Require(run is not null, "run");
            Require(run.Edition == wanted.Edition && run.LargeTables == wanted.LargeTables, "configuration of a run");
        }

        foreach (Finding? finding in context.Runs.SelectMany(run => run.Findings))
            Check(finding, operations);
        Check(context.Release, operations, context.Unreadable);
    }

    private static void Check([System.Diagnostics.CodeAnalysis.NotNull] Finding? finding, Dictionary<string, int> operations)
    {
        Require(finding is not null && RuleIds.All.Contains(finding.Rule), "rule of a finding");
        Require(Enum.IsDefined(finding.Severity), "severity of a finding");
        Require(operations.TryGetValue(finding.Migration, out int count), "migration of a finding");
        Require(finding.Operation is null || (finding.Operation >= 0 && finding.Operation < count), "operation of a finding");
        Require(OperationShape.Form().IsMatch(finding.Shape), "shape of a finding");
        Require(IsFile(finding.File), "file of a finding");
        Require(finding.Line is null or > 0, "line of a finding");
    }

    private static void Check(ReleaseResult release, Dictionary<string, int> operations, IReadOnlyList<string> unreadable)
    {
        Require(release.ModelsRead >= 0 && release.ModelsRead <= operations.Count + unreadable.Count, "number of models");
        Require(release.ModelErrors.Count <= MaxErrors, "number of model errors");
        Require(release.ModelErrors.All(error => error is not null && TypeName().IsMatch(error)), "error of a model");

        var deployed = new HashSet<string>();
        foreach (DeploymentResult? deployment in release.Deployments)
        {
            Require(deployment is not null && CommitId().IsMatch(deployment.Commit), "commit of a deployment");
            Require(deployment.Migrations.Count > 0, "deployment without migrations");
            Require(
                deployment.Migrations.All(id => id is not null && (operations.ContainsKey(id) || unreadable.Contains(id)) && deployed.Add(id)),
                "migration of a deployment");
            foreach (UseResult? use in deployment.Drops.Concat(deployment.Deferred))
            {
                Require(use is not null && use.Rule is RuleIds.MC0001 or RuleIds.MC0002, "rule of a comparison");
                Require(deployment.Migrations.Contains(use.Migration), "migration of a comparison");
                Require(
                    use.Operation >= 0 && operations.TryGetValue(use.Migration, out int count) && use.Operation < count,
                    "operation of a comparison");
                Require(use.Mentions is >= 0 and <= MaxCount && use.Places.Count <= use.Mentions, "number of mentions");
                Require(use.Places.All(place => place is { Line: > 0, File: not null } && IsFile(place.File)), "place of a mention");
            }

            foreach (Finding? finding in deployment.LeftBehind)
            {
                Check(finding, operations);
                Require(finding.Rule == RuleIds.MC0019 && deployment.Migrations.Contains(finding.Migration), "finding of a deployment");
            }

            Require(deployment.NotJudged is >= 0 and <= MaxCount, "number of columns");
            Require(deployment.NullableInRelease is >= 0 and <= MaxCount, "number of nullable columns");
        }
    }

    /// <summary>A path inside the repository.</summary>
    public static bool IsFile(string? path) =>
        path is null || (FilePath().IsMatch(path) && !path.Split('/').Any(part => part is "" or "." or ".."));

    [GeneratedRegex(@"\A\d{1,5}(\.\d{1,5}){1,3}\z", RegexOptions.ECMAScript)]
    private static partial Regex VersionNumber();

    [GeneratedRegex(@"\A[0-9a-f]{40}\z")]
    private static partial Regex CommitId();

    /// <summary>The name given to <c>dotnet ef migrations add</c> can have spaces.</summary>
    [GeneratedRegex(@"\A[A-Za-z0-9_.-][A-Za-z0-9_. -]{0,199}\z")]
    private static partial Regex MigrationId();

    [GeneratedRegex(@"\A[A-Za-z0-9_]{1,100}\z")]
    private static partial Regex TypeName();

    [GeneratedRegex(@"\A[A-Za-z0-9_./ -]{1,400}\z")]
    private static partial Regex FilePath();

    /// <summary>No two colons in a row: they start a command of GitHub Actions.</summary>
    [GeneratedRegex(@"\A[A-Za-z0-9][A-Za-z0-9 .,_-]{0,150}(: [A-Za-z0-9 .,_-]{1,150})?\z")]
    private static partial Regex ErrorText();
}
