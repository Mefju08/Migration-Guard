using System.Text.Json.Nodes;

namespace MigrationGuard.Corpus;

/// <summary>One way to configure the tool. Every DbContext is analyzed in each way that its database has.</summary>
/// <param name="Edition">The value of <c>edition</c> in <c>migrationguard.json</c>, or null to leave it out.</param>
/// <param name="LargeTables">Every table is configured as large. MC0008 and MC0011 report nothing otherwise.</param>
internal sealed record RunConfiguration(string Engine, string? Edition, bool LargeTables)
{
    /// <summary>The repository of a project does not say which edition it is deployed to, so each one is a run of its
    /// own. A database without a value here runs once, without an edition. The raw SQL of the report is counted for the first
    /// edition, and the report names it.</summary>
    private static readonly Dictionary<string, string[]> Editions = new()
    {
        ["sqlserver"] = ["enterprise", "standard"],
    };

    public static IReadOnlyList<RunConfiguration> Of(string engine)
    {
        string?[] editions = Editions.GetValueOrDefault(engine) is { Length: > 0 } values ? values : new string?[] { null };
        return
        [
            .. editions.SelectMany(edition => new[] { false, true }.Select(large => new RunConfiguration(engine, edition, large))),
        ];
    }

    /// <summary>The text of <c>migrationguard.json</c>.</summary>
    /// <param name="tables">All tables of the migrations.</param>
    public string ToJson(IEnumerable<string> tables)
    {
        var config = new JsonObject { ["provider"] = Engine };
        if (Edition is not null)
            config["edition"] = Edition;
        if (LargeTables)
            config["largeTables"] = new JsonArray([.. tables.Distinct().Select(table => (JsonNode)table)]);
        return config.ToJsonString();
    }
}
