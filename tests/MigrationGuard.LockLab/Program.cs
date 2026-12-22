using MigrationGuard.LockLab;

const string Usage = """
    Measures what schema changes lock, and keeps docs/evidence up to date. Needs Docker, except for 'sql' and 'matrix'.

      sql <engine> <version>              print the SQL of every case
      measure <engine> <version>          measure and write docs/evidence/data
              [--check --output <dir>]    compare with docs/evidence/data instead; on a difference
                                          write the new file to <dir> and exit with 1
      matrix                              write docs/evidence/lock-matrix.md from docs/evidence/data

    The net8.0 build measures every case with EF Core 8, the net11.0 build only those EF Core 11 translates
    into other SQL, so run net8.0 first.
    """;

switch (args)
{
    case ["sql", var engine, var version]:
        PrintSql(LabEngine.Find(engine), version);
        return 0;

    case ["measure", var engine, var version]:
        return await MeasureAsync(LabEngine.Find(engine), version, check: false, EvidenceFiles.DataDirectory);

    case ["measure", var engine, var version, "--check", "--output", var directory]:
        return await MeasureAsync(LabEngine.Find(engine), version, check: true, directory);

    case ["matrix"]:
        File.WriteAllText(EvidenceFiles.MatrixPage, LockMatrix.Render(EvidenceFiles.ReadAll()));
        return 0;

    default:
        Console.Error.WriteLine(Usage);
        return 2;
}

static void PrintSql(LabEngine engine, string version)
{
    foreach (LabCase labCase in engine.CasesFor(version))
    {
        foreach (SqlStep step in engine.GenerateSql(labCase, version).SelectMany(steps => steps))
            Console.WriteLine($"{labCase.Id}: {string.Join("; ", step.Statements.Select(s => s.Text))}");
    }
}

static async Task<int> MeasureAsync(LabEngine engine, string version, bool check, string output)
{
    Evidence? measured = await LabRun.MeasureAsync(engine, version);
    string name = Evidence.FileNameOf(engine.Name, version, LabRun.EfCoreMajor);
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
        File.Delete(recordedPath); // this EF Core no longer differs from the reference
    }

    return check ? 1 : 0;
}
