using Microsoft.EntityFrameworkCore.Migrations.Operations;
using MigrationGuard.Core.Tests.Support;

namespace MigrationGuard.Core.Tests;

/// <summary>Advices that work only when their steps are in separate transactions.</summary>
public class OwnTransactionAdviceTests
{
    public static TheoryData<string, int?, bool> Cases
    {
        get
        {
            var data = new TheoryData<string, int?, bool>();
            foreach (string rule in (string[])[RuleIds.MC0004, RuleIds.MC0006, RuleIds.MC0012])
            {
                foreach ((int? major, bool warns) in ((int?, bool)[])[(8, false), (9, true), (10, false), (11, false), (null, true)])
                    data.Add(rule, major, warns);
            }

            return data;
        }
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void Analyze_OnPostgreSql_AdvisesTheNextMigrationAndWarnsAboutEfCore9(string ruleId, int? efCoreMajor, bool warns)
    {
        string advice = Advice(ruleId, efCoreMajor, Build.PostgreSql());

        Assert.Contains("VALIDATE CONSTRAINT", advice);
        Assert.Contains("in the next migration", advice);
        Assert.Equal(warns, advice.Contains("EF Core 9", StringComparison.Ordinal));
        Assert.Equal(warns, advice.Contains("add suppressTransaction: true to VALIDATE CONSTRAINT", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(RuleIds.MC0004)]
    [InlineData(RuleIds.MC0006)]
    [InlineData(RuleIds.MC0012)]
    public void Analyze_OnMySql_SaysNothingAboutTransactions(string ruleId) =>
        Assert.DoesNotContain("EF Core 9", Advice(ruleId, 9, Build.MySql()));

    private static string Advice(string ruleId, int? efCoreMajor, AnalysisContext context)
    {
        MigrationOperation operation = ruleId switch
        {
            RuleIds.MC0004 => Build.SetNotNull("Orders", "Note"),
            RuleIds.MC0006 => Build.AddForeignKey("Orders", "FK_Orders_Customers"),
            _ => Build.AddCheckConstraint("Orders", "CK_Orders_Quantity"),
        };
        MigrationInfo migration = Build.MigrationOnEfCore(efCoreMajor, "001_Add", operation);
        IMigrationRule rule = MigrationAnalyzer.DefaultRules().Single(r => r.Id == ruleId);
        return Assert.Single(new MigrationAnalyzer([rule]).Analyze([migration], context).Diagnostics).SafeAlternative!;
    }
}
