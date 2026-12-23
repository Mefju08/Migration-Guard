namespace MigrationGuard.LockLab;

/// <summary>Where the evidence lives in the repository.</summary>
public static class EvidenceFiles
{
    public static string Root { get; } = FindRoot();

    public static string DataDirectory => Path.Combine(Root, "docs", "evidence", "data");

    public static string TransactionsFile(TransactionEngine engine) =>
        Path.Combine(DataDirectory, "transactions", $"{engine.Name}.json");

    public static string DeploymentsFile(string engine) => Path.Combine(DataDirectory, "deployments", $"{engine}.json");

    /// <summary>Without runs when the file does not exist yet.</summary>
    public static DeploymentEvidence ReadDeployments(string engine) =>
        File.Exists(DeploymentsFile(engine))
            ? DeploymentEvidence.FromJson(File.ReadAllText(DeploymentsFile(engine)))
            : new DeploymentEvidence(engine, []);

    public static string DeploymentsPage => Path.Combine(Root, "docs", "evidence", "rolling-deployment.md");

    public static string MatrixPage => Path.Combine(Root, "docs", "evidence", "lock-matrix.md");

    public static IReadOnlyList<Evidence> ReadAll() =>
        [.. Directory.EnumerateFiles(DataDirectory, "*.json").Order(StringComparer.Ordinal).Select(Read)];

    public static TransactionEvidence ReadTransactions(TransactionEngine engine) =>
        TransactionEvidence.FromJson(File.ReadAllText(TransactionsFile(engine)));

    public static IReadOnlyList<TransactionEvidence> ReadAllTransactions() => [.. TransactionEngine.All.Select(ReadTransactions)];

    public static Evidence Read(string path) => Evidence.FromJson(File.ReadAllText(path));

    private static string FindRoot()
    {
        for (DirectoryInfo? directory = new(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "MigrationGuard.sln")))
                return directory.FullName;
        }

        throw new DirectoryNotFoundException($"No MigrationGuard.sln above {AppContext.BaseDirectory}.");
    }
}
