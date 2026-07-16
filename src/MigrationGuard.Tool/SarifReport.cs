using System.Text.Json;
using System.Text.Json.Nodes;
using MigrationGuard.Core;

namespace MigrationGuard.Tool;

/// <summary>Renders diagnostics as SARIF 2.1.0 (drives GitHub PR annotations).</summary>
internal static class SarifReport
{
    private const string InformationUri = "https://github.com/Mefju08/MigrationGuard";

    public static string Render(IReadOnlyList<Diagnostic> diagnostics)
    {
        ArgumentNullException.ThrowIfNull(diagnostics);

        var rules = new JsonArray();
        foreach (string ruleId in diagnostics.Select(d => d.RuleId).Distinct(StringComparer.Ordinal))
        {
            rules.Add(new JsonObject
            {
                ["id"] = ruleId,
                ["name"] = ruleId,
                ["helpUri"] = RuleDocs.Link(ruleId),
            });
        }

        var results = new JsonArray();
        foreach (Diagnostic d in diagnostics)
        {
            results.Add(new JsonObject
            {
                ["ruleId"] = d.RuleId,
                ["level"] = Level(d.Severity),
                ["message"] = new JsonObject { ["text"] = MessageText(d) },
                ["locations"] = new JsonArray(new JsonObject
                {
                    ["logicalLocations"] = new JsonArray(new JsonObject
                    {
                        ["name"] = d.MigrationId,
                        ["kind"] = "resource",
                    }),
                }),
            });
        }

        var root = new JsonObject
        {
            ["$schema"] = "https://json.schemastore.org/sarif-2.1.0.json",
            ["version"] = "2.1.0",
            ["runs"] = new JsonArray(new JsonObject
            {
                ["tool"] = new JsonObject
                {
                    ["driver"] = new JsonObject
                    {
                        ["name"] = "MigrationGuard",
                        ["informationUri"] = InformationUri,
                        ["version"] = ToolVersion(),
                        ["rules"] = rules,
                    },
                },
                ["results"] = results,
            }),
        };

        return root.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
    }

    private static string Level(Severity severity) => severity switch
    {
        Severity.Error => "error",
        Severity.Warning => "warning",
        _ => "note",
    };

    private static string MessageText(Diagnostic d) =>
        d.SafeAlternative is null ? d.Message : $"{d.Message} Safe alternative: {d.SafeAlternative}";

    private static string ToolVersion() =>
        typeof(SarifReport).Assembly.GetName().Version?.ToString() ?? "1.0.0";
}
