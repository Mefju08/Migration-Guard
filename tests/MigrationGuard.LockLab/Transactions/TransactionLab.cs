using System.Data.Common;
using System.Diagnostics;
using System.Text.Json;
using DotNet.Testcontainers.Containers;

namespace MigrationGuard.LockLab;

/// <summary>Runs the transaction scenarios with every supported EF Core on one throwaway server. EF Core decides about
/// the transactions, not the server, so one version of it is enough.</summary>
public static class TransactionLab
{
    /// <summary>The builds with another EF Core than this one, which is EF Core 8.</summary>
    private static readonly (string Project, string Framework)[] OtherPrograms =
    [
        ("MigrationGuard.LockLab.Ef9", "net8.0"),
        ("MigrationGuard.LockLab.Ef10", "net10.0"),
        ("MigrationGuard.LockLab", "net11.0"),
    ];

    public static async Task<TransactionEvidence> MeasureAsync(TransactionEngine engine)
    {
        LabServer server = ServerOf(engine);
        (IContainer container, string connectionString) = await (engine == TransactionEngine.PostgreSql
            ? PostgreSqlLab.StartServerAsync(server.Version)
            : SqlServerLab.StartServerAsync(server));
        await using (container)
        {
            var runs = new List<TransactionRun> { TransactionProbe.Run(engine, connectionString) };
            foreach ((string project, string framework) in OtherPrograms)
                runs.Add(await RunAsync(project, framework, engine, connectionString));

            await using DbConnection connection = engine.Connect(connectionString);
            await connection.OpenAsync();
            return new TransactionEvidence(engine.Name, server.ToString(), connection.ServerVersion.Split(' ')[0], runs);
        }
    }

    private static LabServer ServerOf(TransactionEngine engine) =>
        engine == TransactionEngine.PostgreSql ? new("17") : new("2025", SqlServerLab.Enterprise);

    private static async Task<TransactionRun> RunAsync(string project, string framework, TransactionEngine engine, string connectionString)
    {
        string configuration = new DirectoryInfo(AppContext.BaseDirectory).Parent!.Name; // Debug or Release
        string program = Path.Combine(EvidenceFiles.Root, "tests", project, "bin", configuration, framework, $"{project}.dll");
        if (!File.Exists(program))
            throw new FileNotFoundException($"{program} is missing. Build MigrationGuard.sln first.");

        var start = new ProcessStartInfo("dotnet") { RedirectStandardOutput = true };
        start.ArgumentList.Add(program);
        start.ArgumentList.Add("migrate");
        start.ArgumentList.Add(engine.Name);
        start.Environment[TransactionProbe.ConnectionVariable] = connectionString;

        using Process process = Process.Start(start)!;
        string output = await process.StandardOutput.ReadToEndAsync();
        await process.WaitForExitAsync();
        return process.ExitCode == 0
            ? JsonSerializer.Deserialize<TransactionRun>(output)!
            : throw new InvalidOperationException($"{project} ({framework}) failed with exit code {process.ExitCode}.");
    }
}
