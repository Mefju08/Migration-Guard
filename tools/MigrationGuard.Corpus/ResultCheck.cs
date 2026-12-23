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
        {
            Require(finding is not null && RuleIds.All.Contains(finding.Rule), "rule of a finding");
            Require(Enum.IsDefined(finding.Severity), "severity of a finding");
            Require(operations.TryGetValue(finding.Migration, out int count), "migration of a finding");
            Require(finding.Operation is null || (finding.Operation >= 0 && finding.Operation < count), "operation of a finding");
            Require(OperationShape.Form().IsMatch(finding.Shape), "shape of a finding");
            Require(IsFile(finding.File), "file of a finding");
            Require(finding.Line is null or > 0, "line of a finding");
        }
    }

    /// <summary>A path inside the repository.</summary>
    private static bool IsFile(string? path) =>
        path is null || (FilePath().IsMatch(path) && !path.Split('/').Any(part => part is "" or "." or ".."));

    [GeneratedRegex(@"\A\d{1,5}(\.\d{1,5}){1,3}\z", RegexOptions.ECMAScript)]
    private static partial Regex VersionNumber();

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
