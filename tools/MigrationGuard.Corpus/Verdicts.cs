using System.Text.Json;
using MigrationGuard.Core;

namespace MigrationGuard.Corpus;

/// <summary>What corpus/README.md defines.</summary>
internal enum Reading
{
    True,
    False,
    Uncertain,
}

/// <summary>The answer for every finding of one shape, from two readings that did not see each other.</summary>
/// <param name="Edition">As in <see cref="RunConfiguration"/>.</param>
/// <param name="Shape">As the runner writes it (<see cref="OperationShape"/>).</param>
internal sealed record Verdict(
    string Rule, string Engine, string? Edition, string Shape, Reading First, Reading Second, string Reason)
{
    public Reading Result => First == Second ? First : Reading.Uncertain;
}

/// <summary>corpus/verdicts/: any number of JSON files, each with a list of <see cref="Verdict"/>.</summary>
internal sealed class Verdicts
{
    private readonly Dictionary<(string Rule, string Engine, string? Edition, string Shape), Verdict> _verdicts = [];

    public Verdicts(IEnumerable<Verdict> verdicts)
    {
        foreach (Verdict verdict in verdicts)
        {
            string shape = $"{verdict.Rule} {verdict.Engine} {verdict.Edition} {verdict.Shape}";
            if (!RuleIds.All.Contains(verdict.Rule) || string.IsNullOrWhiteSpace(verdict.Reason))
                throw new FormatException($"a verdict needs a known rule and a reason: {shape}");
            if (!_verdicts.TryAdd((verdict.Rule, verdict.Engine, verdict.Edition, verdict.Shape), verdict))
                throw new FormatException($"two verdicts for one shape: {shape}");
        }
    }

    public static Verdicts Load(string directory)
    {
        if (!Directory.Exists(directory))
            throw new FormatException($"no such directory: {directory}");
        return new(Directory.GetFiles(directory, "*.json").Order(StringComparer.Ordinal).SelectMany(Read));
    }

    private static Verdict[] Read(string path)
    {
        try
        {
            return JsonSerializer.Deserialize<Verdict[]>(File.ReadAllText(path), CorpusJson.Options)
                ?? throw new FormatException($"{path} is empty");
        }
        catch (JsonException ex)
        {
            throw new FormatException($"{path}: {ex.Message}", ex);
        }
    }

    /// <summary>For a finding that has a verdict.</summary>
    public Reading ResultOf(CountedFinding finding) => Find(finding)!.Result;

    public Verdict? Find(CountedFinding finding) =>
        _verdicts.GetValueOrDefault((finding.Finding.Rule, finding.Engine, finding.Edition, finding.Finding.Shape));
}
