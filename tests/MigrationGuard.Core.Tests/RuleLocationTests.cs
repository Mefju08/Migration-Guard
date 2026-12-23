using Microsoft.EntityFrameworkCore.Migrations.Operations;
using MigrationGuard.Core.Release;
using MigrationGuard.Core.Tests.Support;

namespace MigrationGuard.Core.Tests;

/// <summary>Every built-in rule points its finding at the operation that triggered it.</summary>
public class RuleLocationTests
{
    /// <summary>Rule id and the operations that trigger it; the finding must point at the first of them.</summary>
    public static TheoryData<string, MigrationOperation[]> Cases() => new()
    {
        { RuleIds.MC0001, [Build.DropColumn("t", "c")] },
        { RuleIds.MC0001, [Build.DropTable("t")] },
        { RuleIds.MC0002, [Build.RenameColumn("t", "a", "b")] },
        { RuleIds.MC0002, [Build.RenameTable("a", "b")] },
        { RuleIds.MC0003, [Build.CreateIndex("t", "IX")] },
        { RuleIds.MC0004, [Build.SetNotNull("t", "c")] },
        { RuleIds.MC0005, [Build.AlterColumnType("t", "c", typeof(int), typeof(long), "integer", "bigint")] },
        { RuleIds.MC0006, [Build.AddForeignKey("t", "FK")] },
        // Findings about the whole migration point at the first operation that caused them.
        { RuleIds.MC0007, [Build.UpdateData("t"), Build.DeleteData("t")] },
        { RuleIds.MC0008, [Build.AddColumn("big", "a"), Build.AddColumn("big", "b")] },
        { RuleIds.MC0009, [Build.UpdateData("t"), Build.UpdateData("u")] },
        { RuleIds.MC0010, [Build.Sql("SELECT 1"), Build.Sql("SELECT 2")] },
        { RuleIds.MC0011, [Build.AddNotNullColumnWithDefault("big", "c", sqlDefault: "clock_timestamp()")] },
        { RuleIds.MC0012, [Build.AddCheckConstraint("t", "CK")] },
        { RuleIds.MC0013, [Build.GeneratedColumn("t", "c", stored: true)] },
        { RuleIds.MC0014, [Build.IdentityColumn("t", "c")] },
        { RuleIds.MC0015, [Build.AddUniqueConstraint("t", "AK")] },
        { RuleIds.MC0016, [Build.ColumnOfType("t", "c", "json")] },
        { RuleIds.MC0016, [Build.CreateTable("t", Build.ColumnOfType("t", "c", "json"))] },
        { RuleIds.MC0017, [Build.CreateIndex("t", "IX", "a", "b", "c", "d")] },
        { RuleIds.MC0018, [Build.DropIndex("t", "IX")] },
        { RuleIds.MC0019, [new AlterColumnOperation { Table = "t", Name = "c", ClrType = typeof(string), IsNullable = true }] },
    };

    [Fact]
    public void Cases_CoverEveryBuiltInRule() => Assert.Equal(
        MigrationAnalyzer.DefaultRules().Select(rule => rule.Id),
        Cases().Select(row => (string)row[0]).Distinct());

    [Theory]
    [MemberData(nameof(Cases), DisableDiscoveryEnumeration = true)]
    public void Finding_PointsAtTheTriggeringOperation(string ruleId, MigrationOperation[] triggering)
    {
        MigrationOperation[] up = [Build.AddColumn("other", "harmless"), .. triggering];
        var migration = new MigrationInfo(
            "1_Test", up, [Build.DropColumn("t", "c")],
            location: new SourceLocation("up.cs", 1),
            operationLocations: up.Select((op, index) => (op, index))
                .ToDictionary(x => x.op, x => new SourceLocation("up.cs", 10 + x.index)));
        IMigrationRule rule = MigrationAnalyzer.DefaultRules().Single(r => r.Id == ruleId);

        // Only MC0019 reads this: the operations alone do not show that the column left the model.
        var leftBehind = new ColumnsLeftBehind([new ColumnLeftBehind("1_Test", "t", "c", triggering[0])], []);
        AnalysisContext context = Build.PostgreSql(16, "big").With(release: null, leftBehind);

        Diagnostic finding = Assert.Single(rule.Analyze(migration, context));

        Assert.Equal(new SourceLocation("up.cs", 11), finding.Location);
    }
}
