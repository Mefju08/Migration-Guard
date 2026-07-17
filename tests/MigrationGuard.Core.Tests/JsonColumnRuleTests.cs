using MigrationGuard.Core.Tests.Support;

namespace MigrationGuard.Core.Tests;

public class JsonColumnRuleTests
{
    private readonly JsonColumnRule _rule = new();

    [Fact]
    public void Analyze_JsonColumn_OnPostgreSql_ReportsWarning()
    {
        MigrationInfo migration = Build.Migration("001_Json", [Build.ColumnOfType("Orders", "Payload", "json")]);

        Diagnostic diagnostic = Assert.Single(_rule.Analyze(migration, Build.PostgreSql()));

        Assert.Equal(RuleIds.MC0016, diagnostic.RuleId);
        Assert.Equal(Severity.Warning, diagnostic.Severity);
        Assert.Contains("jsonb", diagnostic.Message);
    }

    [Fact]
    public void Analyze_JsonbColumn_IsSilent()
    {
        MigrationInfo migration = Build.Migration("002_Jsonb", [Build.ColumnOfType("Orders", "Payload", "jsonb")]);

        Assert.Empty(_rule.Analyze(migration, Build.PostgreSql()));
    }

    [Fact]
    public void Analyze_TextColumn_IsSilent()
    {
        MigrationInfo migration = Build.Migration("003_Text", [Build.ColumnOfType("Orders", "Note", "text")]);

        Assert.Empty(_rule.Analyze(migration, Build.PostgreSql()));
    }

    [Fact]
    public void Analyze_OnUnknownProvider_IsSilent()
    {
        MigrationInfo migration = Build.Migration("004_Json", [Build.ColumnOfType("Orders", "Payload", "json")]);

        Assert.Empty(_rule.Analyze(migration, Build.UnknownProvider()));
    }
}
