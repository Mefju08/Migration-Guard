using System.Text.Json;
using MigrationGuard.LockLab;

const string Usage = """
    Measures what schema changes lock, and keeps docs/evidence up to date. Needs Docker, except for 'sql' and 'matrix'.

      sql <engine> <version>              print the SQL of every case
      measure <engine> <version>          measure and write docs/evidence/data
              [--check --output <dir>]    compare with docs/evidence/data instead; on a difference
                                          write the new file to <dir> and exit with 1
      transactions                        run migrations with EF Core 8, 9, 10 and 11 and write which
              [--check --output <dir>]    statements shared a transaction; net8.0 build only
      matrix                              write docs/evidence/lock-matrix.md from docs/evidence/data

    The net8.0 build measures every case with EF Core 8, the net11.0 build only those EF Core 11 translates
    into other SQL, so run net8.0 first. On MySQL it is followed by Oracle's provider,
    also only for the cases with other SQL.
    """;

switch (args)
{
    case ["sql", var engine, var version]:
        PrintSql(engine, version);
        return 0;

    case ["measure", var engine, var version]:
        return await MeasureAllAsync(engine, version, check: false, EvidenceFiles.DataDirectory);

    case ["measure", var engine, var version, "--check", "--output", var directory]:
        return await MeasureAllAsync(engine, version, check: true, directory);

    case ["transactions", .. var options] when LabRun.EfCoreMajor == Evidence.ReferenceEfCoreMajor
        && options is [] or ["--check", "--output", _]:
        return await MeasureTransactionsAsync(options is [_, _, var output] ? output : null);

    // Started by 'transactions' in the build with another EF Core.
    case ["migrate", var connectionString]:
        Console.WriteLine(JsonSerializer.Serialize(TransactionProbe.Run(connectionString)));
        return 0;

    case ["matrix"]:
        File.WriteAllText(EvidenceFiles.MatrixPage, LockMatrix.Render(EvidenceFiles.ReadAll(), EvidenceFiles.ReadTransactions()));
        return 0;

    default:
        Console.Error.WriteLine(Usage);
        return 2;
}

static void PrintSql(string name, string version)
{
    foreach (LabEngine engine in LabEngine.WithEveryProviderOf(name))
    {
        Console.WriteLine($"-- {engine.ProviderAssembly(version).GetName().Name}");
        foreach (LabCase labCase in engine.CasesFor(version))
        {
            foreach (SqlStep step in engine.GenerateSql(labCase, version).SelectMany(steps => steps))
                Console.WriteLine($"{labCase.Id}: {string.Join("; ", step.Statements.Select(s => s.Text))}");
        }
    }
}

static async Task<int> MeasureTransactionsAsync(string? checkOutput)
{
    TransactionEvidence measured = await TransactionLab.MeasureAsync();
    if (checkOutput is not null && measured.SaysTheSameAs(EvidenceFiles.ReadTransactions()))
    {
        Console.WriteLine("transactions: the same as in the repository.");
        return 0;
    }

    string path = checkOutput is null
        ? EvidenceFiles.TransactionsFile
        : Path.Combine(checkOutput, "transactions", Path.GetFileName(EvidenceFiles.TransactionsFile));
    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
    File.WriteAllText(path, measured.ToJson());
    if (checkOutput is null)
        return 0;

    Console.Error.WriteLine("transactions: differs from the repository.");
    return 1;
}

static async Task<int> MeasureAllAsync(string name, string version, bool check, string output)
{
    int exitCode = 0;
    foreach (LabEngine engine in LabEngine.WithEveryProviderOf(name))
        exitCode = Math.Max(exitCode, await MeasureAsync(engine, version, check, output));
    return exitCode;
}

static async Task<int> MeasureAsync(LabEngine engine, string version, bool check, string output)
{
    Evidence? measured = await LabRun.MeasureAsync(engine, version);
    string name = Evidence.FileNameOf(engine.Name, version, LabRun.BuildFor(engine, version));
    string recordedPath = Path.Combine(EvidenceFiles.DataDirectory, name);

    if (check)
    {
        Evidence? recorded = File.Exists(recordedPath) ? EvidenceFiles.Read(recordedPath) : null;
        string[] differences = [.. LabRun.Differences(recorded, measured)];
        if (differences.Length == 0)
        {
            Console.WriteLine($"{name}: the same as in the repository.");
            return 0;
        }

        Console.Error.WriteLine($"{name}: differs from the repository in {string.Join(", ", differences)}.");
    }

    if (measured is not null)
    {
        Directory.CreateDirectory(output);
        File.WriteAllText(Path.Combine(output, name), measured.ToJson());
    }
    else if (!check)
    {
        File.Delete(recordedPath); // this build no longer differs from the reference
    }

    return check ? 1 : 0;
}
