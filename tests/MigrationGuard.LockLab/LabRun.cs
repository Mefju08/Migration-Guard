using System.Reflection;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations;

namespace MigrationGuard.LockLab;

/// <summary>One run of the lab: all cases of one engine version, with the EF Core of this build.</summary>
public static class LabRun
{
    public static int EfCoreMajor => Version.Parse(PackageVersion.Of(typeof(Migration).Assembly)).Major;

    /// <summary>The <see cref="Evidence.Build"/> of what this program measures.</summary>
    public static string? BuildFor(LabEngine engine, LabServer server) =>
        Evidence.BuildOf(EfCoreMajor, engine.ProviderAssembly(server).GetName().Name!);

    /// <summary>Null when this build generates the same SQL as the reference for every case.</summary>
    public static async Task<Evidence?> MeasureAsync(LabEngine engine, LabServer server)
    {
        IReadOnlyList<LabCase> cases = CasesToMeasure(engine, server);
        if (cases.Count == 0)
            return null;

        await using Lab lab = await engine.StartLab(server);
        var results = new List<CaseResult>();
        foreach (LabCase labCase in cases)
            results.AddRange(await lab.MeasureAsync(labCase, engine.GenerateSql(labCase, server)));

        Assembly provider = engine.ProviderAssembly(server);
        return new Evidence
        {
            Engine = engine.Name,
            Version = server.Version,
            Edition = server.Edition,
            ServerVersion = lab.ServerVersion,
            EfCore = PackageVersion.Of(typeof(Migration).Assembly),
            Provider = provider.GetName().Name!,
            ProviderVersion = PackageVersion.Of(provider),
            Cases = results,
        };
    }

    /// <summary>Every case with the reference build; with another one, the cases that get other SQL.</summary>
    public static IReadOnlyList<LabCase> CasesToMeasure(LabEngine engine, LabServer server)
    {
        IEnumerable<LabCase> cases = engine.MeasuredCasesFor(server);
        if (BuildFor(engine, server) is null)
            return [.. cases];

        Evidence reference = EvidenceFiles.Read(Path.Combine(
            EvidenceFiles.DataDirectory, Evidence.FileNameOf(engine.Name, server, build: null)));
        return [.. cases.Where(c => !HasSameSql(reference, engine, c))];
    }

    /// <summary>Whether this build still generates the SQL that was measured. After an engine error the rest of
    /// the case was not run, so only the measured part is compared.</summary>
    public static bool HasSameSql(Evidence evidence, LabEngine engine, LabCase labCase)
    {
        SqlStep[] steps = [.. engine.GenerateSql(labCase, evidence.Server).SelectMany(steps => steps)];
        LabStatement[][] generated = [.. StatementsUpToEachMeasuredStep(steps)];
        CaseResult[] results = [.. evidence.Cases.Where(result => result.Id == labCase.Id)];
        return results.Length > 0 && results.All(result =>
            (result.Steps.Count == generated.Length || result.Steps[^1].Error is not null)
            && result.Steps.Zip(generated).All(pair => (pair.First.Preparation ?? []).Concat(pair.First.Sql).SequenceEqual(pair.Second)));
    }

    private static IEnumerable<LabStatement[]> StatementsUpToEachMeasuredStep(IEnumerable<SqlStep> steps)
    {
        var statements = new List<LabStatement>();
        foreach (SqlStep step in steps)
        {
            statements.AddRange(step.Statements);
            if (!step.Measured)
                continue;

            yield return [.. statements];
            statements.Clear();
        }
    }

    /// <summary>Ids of the cases with another result, and what else differs. The exact version of the server may
    /// differ: a patch release that behaves the same is no news.</summary>
    public static IEnumerable<string> Differences(Evidence? recorded, Evidence? measured)
    {
        if (recorded is null || measured is null)
            return recorded is null && measured is null ? [] : ["the whole file"];

        IEnumerable<string> cases = recorded.Cases.Concat(measured.Cases)
            .Select(result => result.Id)
            .Distinct()
            .Where(id => OnlyCase(recorded, id) != OnlyCase(measured, id));
        return Header(recorded) == Header(measured)
            ? cases
            : cases.Prepend("the versions of EF Core or its provider");
    }

    private static string Header(Evidence evidence) =>
        (evidence with { ServerVersion = "", Cases = [] }).ToJson();

    private static string OnlyCase(Evidence evidence, string id) =>
        Evidence.CasesToJson(evidence.Cases.Where(result => result.Id == id));
}
