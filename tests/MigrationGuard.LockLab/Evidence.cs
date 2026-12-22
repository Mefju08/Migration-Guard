using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MigrationGuard.LockLab;

/// <summary>What one run of the lab found: one engine version, one build of the lab. This is the file in
/// <c>docs/evidence/data/</c>; it holds conclusions only, so that two runs on different machines are equal.</summary>
public sealed record Evidence
{
    /// <summary><c>postgresql</c>, <c>mysql</c> or <c>sqlserver</c>.</summary>
    public required string Engine { get; init; }

    /// <summary>The supported version, e.g. <c>18</c> or <c>8.4</c>.</summary>
    public required string Version { get; init; }

    /// <summary><c>enterprise</c> or <c>standard</c>, on an engine whose editions behave differently.</summary>
    public string? Edition { get; init; }

    /// <summary>The exact version the server reports. Left out when two runs are compared.</summary>
    public required string ServerVersion { get; init; }

    public required string EfCore { get; init; }

    public required string Provider { get; init; }

    public required string ProviderVersion { get; init; }

    public required IReadOnlyList<CaseResult> Cases { get; init; }

    [JsonIgnore]
    public LabServer Server => new(Version, Edition);

    [JsonIgnore]
    public int EfCoreMajor => System.Version.Parse(EfCore).Major;

    /// <summary>Null for the reference, which has a result for every case: EF Core 8, on MySQL with Pomelo. Another
    /// EF Core or provider has a file of its own, with only the cases it translates into other SQL.</summary>
    [JsonIgnore]
    public string? Build => BuildOf(EfCoreMajor, Provider);

    [JsonIgnore]
    public string FileName => FileNameOf(Engine, Server, Build);

    public static string? BuildOf(int efCoreMajor, string provider) =>
        provider == OracleProvider ? "oracle"
        : efCoreMajor == ReferenceEfCoreMajor ? null
        : $"efcore-{efCoreMajor}";

    public static string FileNameOf(string engine, LabServer server, string? build) =>
        build is null ? $"{engine}-{server}.json" : $"{engine}-{server}-{build}.json";

    public const string OracleProvider = "MySql.EntityFrameworkCore";

    public const int ReferenceEfCoreMajor = 8;

    internal static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public string ToJson() => ToJson(this);

    internal static string ToJson<T>(T file) => JsonSerializer.Serialize(file, Json).ReplaceLineEndings("\n") + "\n";

    public static string CasesToJson(IEnumerable<CaseResult> cases) => JsonSerializer.Serialize(cases, Json);

    public static Evidence FromJson(string json) => JsonSerializer.Deserialize<Evidence>(json, Json)!;
}

/// <param name="Id">The <see cref="LabCase.Id"/>.</param>
/// <param name="Variant">The <see cref="LabVariant.Name"/>, when the case has variants.</param>
/// <param name="Steps">One per transaction, or per statement that runs outside of one.</param>
public sealed record CaseResult(string Id, string? Variant, IReadOnlyList<StepResult> Steps);

/// <summary>What was seen after the statements of a step ran and before they were committed or, for a statement
/// that commits by itself, while it was running. A missing value was not measured.</summary>
public sealed record StepResult
{
    public required IReadOnlyList<LabStatement> Sql { get; init; }

    /// <summary>What ran before this step without being measured, e.g. a backfill.</summary>
    public IReadOnlyList<LabStatement>? Preparation { get; init; }

    /// <summary>The engine's error, when the step does not run; nothing else is measured then.</summary>
    public string? Error { get; init; }

    /// <summary>Locks on the tables that existed before the case.</summary>
    public IReadOnlyList<TableLock> Locks { get; init; } = [];

    /// <summary>Every row of <c>orders</c> was read.</summary>
    public bool? ReadsEveryRow { get; init; }

    /// <summary>Every row of <c>orders</c> was written again, to new storage or where it was.</summary>
    public bool? RewritesTable { get; init; }

    /// <summary>The work is larger for 40,000 rows than for 1,000.</summary>
    public bool? WorkGrowsWithTable { get; init; }

    /// <summary>The query of the application version that is still running fails afterwards.</summary>
    public bool? BreaksPreviousVersion { get; init; }

    [JsonIgnore]
    public bool BlocksReads => Locks.Any(l => l.BlocksReads);

    [JsonIgnore]
    public bool BlocksWrites => Locks.Any(l => l.BlocksWrites);
}

/// <param name="Text">On one line.</param>
/// <param name="HandWritten">True when the case spells the SQL out instead of EF Core's generator.</param>
/// <param name="OutsideTransaction">True when EF Core runs it with <c>suppressTransaction</c>.</param>
public sealed record LabStatement(
    string Text,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool HandWritten = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool OutsideTransaction = false);

/// <param name="Table">The table.</param>
/// <param name="Mode">The strongest lock, as the engine calls it.</param>
/// <param name="BlocksReads">A read from another connection had to wait.</param>
/// <param name="BlocksWrites">A write from another connection had to wait.</param>
public sealed record TableLock(string Table, string Mode, bool BlocksReads, bool BlocksWrites);
