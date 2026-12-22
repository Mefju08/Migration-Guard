using System.Diagnostics;
using System.Text.Json;
using DotNet.Testcontainers.Containers;
using Npgsql;

namespace MigrationGuard.LockLab;

/// <summary>Runs the transaction scenarios with every supported EF Core on one throwaway server. EF Core decides about
/// the transactions, not the server, so one version of it is enough.</summary>
public static class TransactionLab
{
    private const string ServerMajor = "17";

    /// <summary>The builds with another EF Core than this one, which is EF Core 8.</summary>
    private static readonly (string Project, string Framework)[] OtherPrograms =
    [
        ("MigrationGuard.LockLab.Ef9", "net8.0"),
        ("MigrationGuard.LockLab.Ef10", "net10.0"),
        ("MigrationGuard.LockLab", "net11.0"),
    ];

    public static async Task<TransactionEvidence> MeasureAsync()
    {
        (IContainer container, string connectionString) = await PostgreSqlLab.StartServerAsync(ServerMajor);
        await using (container)
        {
            var runs = new List<TransactionRun> { TransactionProbe.Run(connectionString) };
            foreach ((string project, string framework) in OtherPrograms)
                runs.Add(await RunAsync(project, framework, connectionString));

            await using var connection = new NpgsqlConnection(connectionString);
            await connection.OpenAsync();
            return new TransactionEvidence(LabEngine.PostgreSql.Name, ServerMajor, connection.PostgreSqlVersion.ToString(), runs);
        }
    }

    private static async Task<TransactionRun> RunAsync(string project, string framework, string connectionString)
    {
        string configuration = new DirectoryInfo(AppContext.BaseDirectory).Parent!.Name; // Debug or Release
        string program = Path.Combine(EvidenceFiles.Root, "tests", project, "bin", configuration, framework, $"{project}.dll");
        if (!File.Exists(program))
            throw new FileNotFoundException($"{program} is missing. Build MigrationGuard.sln first.");

        var start = new ProcessStartInfo("dotnet") { RedirectStandardOutput = true };
        start.ArgumentList.Add(program);
        start.ArgumentList.Add("migrate");
        start.ArgumentList.Add(connectionString);

        using Process process = Process.Start(start)!;
        string output = await process.StandardOutput.ReadToEndAsync();
        await process.WaitForExitAsync();
        return process.ExitCode == 0
            ? JsonSerializer.Deserialize<TransactionRun>(output)!
            : throw new InvalidOperationException($"{project} ({framework}) failed with exit code {process.ExitCode}.");
    }
}
