using System.Text.Json;
using System.Text.Json.Serialization;

namespace MigrationGuard.LockLab;

/// <summary>What the old and the new version of an application can do with one table during and after a deployment. This is
/// the file in <c>docs/evidence/data/deployments/</c>.</summary>
public sealed record DeploymentEvidence(string Engine, IReadOnlyList<DeploymentRun> Runs)
{
    public string ToJson() => Evidence.ToJson(this);

    public static DeploymentEvidence FromJson(string json) => JsonSerializer.Deserialize<DeploymentEvidence>(json, Evidence.Json)!;

    /// <summary>The same with new results for some servers and providers.</summary>
    public DeploymentEvidence With(IReadOnlyList<DeploymentRun> runs) => this with
    {
        Runs =
        [
            .. Runs.Where(run => !runs.Any(run.IsRepeatedBy)).Concat(runs)
                .OrderBy(run => System.Version.Parse(run.Version.Contains('.') ? run.Version : run.Version + ".0"))
                .ThenBy(run => run.EfCoreMajor)
                .ThenBy(run => run.Provider, StringComparer.Ordinal),
        ],
    };
}

/// <param name="Version">The supported version of the server, without an edition: they do not differ here.</param>
/// <param name="ServerVersion">The exact version the server reports. Left out when two runs are compared.</param>
public sealed record DeploymentRun(
    string Version, string ServerVersion, string EfCore, string Provider, string ProviderVersion, IReadOnlyList<ScenarioResult> Scenarios)
{
    [JsonIgnore]
    public int EfCoreMajor => System.Version.Parse(EfCore).Major;

    public ScenarioResult Scenario(string id) => Scenarios.Single(scenario => scenario.Id == id);

    public bool IsRepeatedBy(DeploymentRun other) =>
        (Version, EfCoreMajor, Provider) == (other.Version, other.EfCoreMajor, other.Provider);

    /// <summary>A patch release of the server that behaves the same is no news.</summary>
    public bool SaysTheSameAs(DeploymentRun other) =>
        Evidence.ToJson(this with { ServerVersion = "" }) == Evidence.ToJson(other with { ServerVersion = "" });
}

/// <param name="Id">The <see cref="DeploymentScenario.Id"/>.</param>
/// <param name="Releases">The deployed ones, so without the one whose migration the database rejects.</param>
/// <param name="RejectedMigration">The error; null when every migration ran.</param>
public sealed record ScenarioResult(string Id, IReadOnlyList<ReleaseResult> Releases, string? RejectedMigration = null)
{
    [JsonIgnore]
    public bool IsSafe => RejectedMigration is null && Releases.All(release => release.IsSafe);
}

/// <summary>What each version can do after the migration. The value is <see cref="Works"/> or the error.</summary>
/// <param name="NewWrites">The new version adds two rows.</param>
/// <param name="OldReads">The old version reads all rows, also the new ones; null when there are none.</param>
public sealed record ReleaseResult(string NewWrites, string? OldReads, string OldWrites, string NewReads)
{
    public const string Works = "works";
    public const string RowIsMissing = "the new rows are missing";

    [JsonIgnore]
    public bool IsSafe => this is { NewWrites: Works, OldReads: Works, OldWrites: Works, NewReads: Works };
}
