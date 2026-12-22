using System.Text.Json;

namespace MigrationGuard.LockLab;

/// <summary>Which statements <c>Migrate()</c> ran in one transaction, for every supported EF Core. This is the file in
/// <c>docs/evidence/data/transactions/</c>.</summary>
public sealed record TransactionEvidence(string Engine, string Version, string ServerVersion, IReadOnlyList<TransactionRun> Runs)
{
    public string ToJson() => Evidence.ToJson(this);

    public static TransactionEvidence FromJson(string json) => JsonSerializer.Deserialize<TransactionEvidence>(json, Evidence.Json)!;

    /// <summary>A patch release of the server that behaves the same is no news.</summary>
    public bool SaysTheSameAs(TransactionEvidence other) =>
        (this with { ServerVersion = "" }).ToJson() == (other with { ServerVersion = "" }).ToJson();
}
