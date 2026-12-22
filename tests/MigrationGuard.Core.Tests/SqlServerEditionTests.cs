using Microsoft.EntityFrameworkCore.Migrations.Operations;
using MigrationGuard.Core.Tests.Support;

namespace MigrationGuard.Core.Tests;

/// <summary>
/// What the edition of SQL Server changes. The lock lab measured both kinds of edition on SQL Server 2017 to 2025; the
/// evidence tests compare the rules with it, these tests also cover an edition nobody configured.
/// </summary>
public class SqlServerEditionTests
{
    private const SqlServerEdition Enterprise = SqlServerEdition.Enterprise;
    private const SqlServerEdition Standard = SqlServerEdition.Standard;

    /// <summary>Every way to say the edition, so that each row below holds for the file and for the code.</summary>
    public static TheoryData<string> Configurations => ["code", "sqlserver", "mssql", "sql-server"];

    [Theory]
    [MemberData(nameof(Configurations))]
    public void PlainIndex_IsAWarningWithTheAdviceOfTheEdition(string configuration)
    {
        MigrationOperation index = Build.CreateIndex("Orders", "IX_Orders_Note");

        Diagnostic enterprise = Assert.Single(Analyze(RuleIds.MC0003, configuration, Enterprise, index));
        Assert.Equal(Severity.Warning, enterprise.Severity);
        AssertOnlineOnly(enterprise.SafeAlternative!, "IsCreatedOnline()");

        Diagnostic standard = Assert.Single(Analyze(RuleIds.MC0003, configuration, Standard, index));
        Assert.Equal(Severity.Warning, standard.Severity);
        AssertWindowOnly(standard.SafeAlternative!, "WITH (ONLINE = ON)");

        Diagnostic unknown = Assert.Single(Analyze(RuleIds.MC0003, configuration, edition: null, index));
        Assert.Equal(Severity.Warning, unknown.Severity);
        AssertBoth(unknown.SafeAlternative!, "IsCreatedOnline()");
    }

    [Theory]
    [MemberData(nameof(Configurations))]
    public void OnlineIndex_AloneInItsTransaction_FailsOnlyOnStandard(string configuration)
    {
        MigrationOperation index = Online("Orders", "IX_Orders_Note");

        Assert.Empty(Analyze(RuleIds.MC0003, configuration, Enterprise, index));
        Assert.Empty(Analyze(RuleIds.MC0003, configuration, edition: null, index));
        AssertFails(Assert.Single(Analyze(RuleIds.MC0003, configuration, Standard, index)));
    }

    [Theory]
    [MemberData(nameof(Configurations))]
    public void OnlineIndex_NotAloneInItsTransaction_WaitsForItsEndOrFails(string configuration)
    {
        MigrationOperation[] operations = [Build.AddColumn("Orders", "Extra"), Online("Orders", "IX_Orders_Note")];

        Assert.All(
            [Analyze(RuleIds.MC0003, configuration, Enterprise, operations), Analyze(RuleIds.MC0003, configuration, edition: null, operations)],
            found =>
            {
                Diagnostic diagnostic = Assert.Single(found);
                Assert.Equal(Severity.Warning, diagnostic.Severity);
                Assert.Contains("until the transaction ends", diagnostic.Message);
            });
        AssertFails(Assert.Single(Analyze(RuleIds.MC0003, configuration, Standard, operations)));
    }

    [Fact]
    public void OnlineIndex_OnANewTable_FailsOnStandardToo()
    {
        // Nobody waits for a lock on a new table, but the migration still ends with the error.
        MigrationOperation[] operations = [Build.CreateTable("Notes"), Online("Notes", "IX_Notes_Text")];

        AssertFails(Assert.Single(Analyze(RuleIds.MC0003, "code", Standard, operations)));
        Assert.Empty(Analyze(RuleIds.MC0003, "code", Enterprise, operations));
    }

    [Theory]
    [InlineData("SqlServer:Online", false)]
    [InlineData("Npgsql:CreatedConcurrently", true)]
    public void IndexTheProviderBuildsOffline_DoesNotFail(string annotation, bool value)
    {
        MigrationOperation index = Build.Annotated(Build.CreateIndex("Orders", "IX_a"), annotation, value);

        Assert.Equal(Severity.Warning, Assert.Single(Analyze(RuleIds.MC0003, "code", Standard, index)).Severity);
    }

    [Theory]
    [MemberData(nameof(Configurations))]
    public void SetNotNull_AdviceDependsOnTheEdition(string configuration)
    {
        const string Statement = "ALTER COLUMN ... WITH (ONLINE = ON)";
        MigrationOperation change = Build.SetNotNull("Orders", "Note");

        Diagnostic enterprise = Assert.Single(Analyze(RuleIds.MC0004, configuration, Enterprise, change));
        Diagnostic standard = Assert.Single(Analyze(RuleIds.MC0004, configuration, Standard, change));
        Diagnostic unknown = Assert.Single(Analyze(RuleIds.MC0004, configuration, edition: null, change));

        Assert.All([enterprise, standard, unknown], d => Assert.Equal(Severity.Warning, d.Severity));
        AssertOnlineOnly(enterprise.SafeAlternative!, Statement);
        Assert.Contains("error 5074", enterprise.SafeAlternative);
        AssertWindowOnly(standard.SafeAlternative!, Statement);
        AssertBoth(unknown.SafeAlternative!, Statement);
    }

    [Theory]
    [MemberData(nameof(Configurations))]
    public void TypeChange_AdviceDependsOnTheEdition(string configuration)
    {
        const string Statement = "ALTER COLUMN ... WITH (ONLINE = ON)";
        const string NewColumn = "Add a new column of the target type, backfill in batches";
        MigrationOperation change = Build.AlterColumnType("Orders", "Id", typeof(int), typeof(long), "int", "bigint");

        Diagnostic enterprise = Assert.Single(Analyze(RuleIds.MC0005, configuration, Enterprise, change));
        Diagnostic standard = Assert.Single(Analyze(RuleIds.MC0005, configuration, Standard, change));
        Diagnostic unknown = Assert.Single(Analyze(RuleIds.MC0005, configuration, edition: null, change));

        Assert.All([enterprise, standard, unknown], d => Assert.Equal(Severity.Error, d.Severity));
        AssertOnlineOnly(enterprise.SafeAlternative!, Statement);
        AssertWindowOnly(standard.SafeAlternative!, Statement);
        Assert.Contains(NewColumn, enterprise.SafeAlternative);
        Assert.DoesNotContain("every edition", enterprise.SafeAlternative);
        Assert.Contains(NewColumn, standard.SafeAlternative);
        AssertBoth(unknown.SafeAlternative!, Statement);
        Assert.Contains(NewColumn, unknown.SafeAlternative, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [MemberData(nameof(Configurations))]
    public void UniqueConstraint_AdviceDependsOnTheEdition(string configuration)
    {
        const string Statement = "UNIQUE (...) WITH (ONLINE = ON)";
        MigrationOperation constraint = Build.AddUniqueConstraint("Orders", "AK_Orders_Code");

        Diagnostic enterprise = Assert.Single(Analyze(RuleIds.MC0015, configuration, Enterprise, constraint));
        Diagnostic standard = Assert.Single(Analyze(RuleIds.MC0015, configuration, Standard, constraint));
        Diagnostic unknown = Assert.Single(Analyze(RuleIds.MC0015, configuration, edition: null, constraint));

        Assert.All([enterprise, standard, unknown], d => Assert.Equal(Severity.Error, d.Severity));
        AssertOnlineOnly(enterprise.SafeAlternative!, Statement);
        AssertWindowOnly(standard.SafeAlternative!, Statement);
        AssertBoth(unknown.SafeAlternative!, Statement);
    }

    [Theory]
    [InlineData(RuleIds.MC0004)]
    [InlineData(RuleIds.MC0005)]
    public void OnlineAlterColumn_IsNotAdvisedBefore2016(string ruleId)
    {
        MigrationOperation change = ruleId == RuleIds.MC0004
            ? Build.SetNotNull("Orders", "Note")
            : Build.AlterColumnType("Orders", "Id", typeof(int), typeof(long), "int", "bigint");

        string advice = Assert.Single(Analyze(ruleId, new AnalysisContext(DbProvider.SqlServer(2014, Enterprise)), change)).SafeAlternative!;

        AssertWindowOnly(advice, "ALTER COLUMN ... WITH (ONLINE = ON)");
    }

    [Theory]
    [InlineData(RuleIds.MC0003)]
    [InlineData(RuleIds.MC0004)]
    [InlineData(RuleIds.MC0005)]
    [InlineData(RuleIds.MC0015)]
    public void SharedTransactionOfEfCore9_MattersOnlyForAnOnlineAdvice(string ruleId)
    {
        MigrationOperation operation = ruleId switch
        {
            RuleIds.MC0003 => Build.CreateIndex("Orders", "IX_Orders_Note"),
            RuleIds.MC0004 => Build.SetNotNull("Orders", "Note"),
            RuleIds.MC0005 => Build.AlterColumnType("Orders", "Id", typeof(int), typeof(long), "int", "bigint"),
            _ => Build.AddUniqueConstraint("Orders", "AK_Orders_Code"),
        };

        Assert.Contains("EF Core 9 runs all pending migrations in one transaction", Advice(Enterprise));
        Assert.DoesNotContain("EF Core 9", Advice(Standard));

        string Advice(SqlServerEdition edition) => Assert.Single(Analyze(
            ruleId, new AnalysisContext(DbProvider.SqlServer(2022, edition)), Build.MigrationOnEfCore(9, "001_Change", operation))).SafeAlternative!;
    }

    [Theory]
    [MemberData(nameof(Configurations))]
    public void ColumnWithAConstant_IsSilentOnlyOnEnterprise(string configuration)
    {
        MigrationOperation column = ColumnWithDefault("int", constant: 0);

        Assert.Empty(Analyze(RuleIds.MC0011, configuration, Enterprise, column));

        Diagnostic standard = Assert.Single(Analyze(RuleIds.MC0011, configuration, Standard, column));
        Assert.Equal(Severity.Warning, standard.Severity);
        Assert.Contains("this rewrites the entire table", standard.Message);
        Assert.DoesNotContain("Enterprise", standard.SafeAlternative);

        Diagnostic unknown = Assert.Single(Analyze(RuleIds.MC0011, configuration, edition: null, column));
        Assert.Equal(Severity.Warning, unknown.Severity);
        Assert.Contains("this may rewrite the entire table", unknown.Message);
        Assert.Contains("\"edition\"", unknown.SafeAlternative);
    }

    [Theory]
    [InlineData(2012, false)]
    [InlineData(2008, true)]
    public void ColumnWithAConstant_IsMetadataOnlySince2012(int version, bool reported) =>
        Assert.Equal(reported, Analyze(
            RuleIds.MC0011, new AnalysisContext(DbProvider.SqlServer(version, Enterprise), ["Orders"]), ColumnWithDefault("int", constant: 0)).Count > 0);

    [Theory]
    [InlineData("0")]
    [InlineData("((0))")]
    [InlineData("-1.5")]
    [InlineData("0x01")]
    [InlineData("'new'")]
    [InlineData("N'it''s new'")]
    [InlineData("(N'')")]
    [InlineData("GETUTCDATE()")]
    [InlineData("(getdate())")]
    [InlineData("getdate ( )")]
    [InlineData("CURRENT_TIMESTAMP")]
    [InlineData("SYSDATETIME()")]
    [InlineData(" sysutcdatetime() ")]
    [InlineData("SYSDATETIMEOFFSET()")]
    public void ColumnWithAnExpressionEvaluatedOnce_IsSilentOnEnterprise(string sql)
    {
        Assert.Empty(AddWithSql("datetime2", sql, Enterprise));
        Assert.Single(AddWithSql("datetime2", sql, Standard));
        Assert.Single(AddWithSql("datetime2", sql, edition: null));
    }

    [Theory]
    [InlineData("NEWID()")]
    [InlineData("NEWSEQUENTIALID()")]
    [InlineData("NEXT VALUE FOR numbers")]
    [InlineData("dbo.f()")]
    [InlineData("CONVERT(date, GETDATE())")]
    [InlineData("('a') + (NEWID())")]
    [InlineData("'a' + dbo.f() + 'b'")]
    [InlineData("GETDATE() + 1")]
    [InlineData("'unfinished")]
    public void ColumnWithAnyOtherExpression_IsReportedInEveryEdition(string sql)
    {
        Assert.Single(AddWithSql("uniqueidentifier", sql, Enterprise));
        Assert.Single(AddWithSql("uniqueidentifier", sql, Standard));
        Assert.Single(AddWithSql("uniqueidentifier", sql, edition: null));
    }

    [Theory]
    [InlineData("bit")]
    [InlineData("decimal(18,2)")]
    [InlineData("money")]
    [InlineData("float")]
    [InlineData("datetimeoffset(3)")]
    [InlineData("time")]
    [InlineData("uniqueidentifier")]
    [InlineData("NVARCHAR(100)")]
    [InlineData("varchar(8000)")]
    [InlineData("char(10)")]
    [InlineData("varbinary(100)")]
    public void ColumnOfATypeWithALimitedSize_IsSilentOnEnterprise(string type) =>
        Assert.Empty(Analyze(RuleIds.MC0011, "code", Enterprise, ColumnWithDefault(type, constant: 0)));

    [Theory]
    [InlineData(null)]
    [InlineData("nvarchar(max)")]
    [InlineData("varchar(MAX)")]
    [InlineData("varbinary(max)")]
    [InlineData("nvarchar")]
    [InlineData("text")]
    [InlineData("ntext")]
    [InlineData("image")]
    [InlineData("xml")]
    [InlineData("hierarchyid")]
    [InlineData("geometry")]
    [InlineData("geography")]
    [InlineData("json")]
    [InlineData("vector(3)")]
    [InlineData("rowversion")]
    [InlineData("sql_variant")]
    [InlineData("dbo.PhoneNumber")]
    [InlineData("nvarchar(50) COLLATE Latin1_General_CI_AS")]
    public void ColumnOfAnyOtherType_IsReportedOnEnterprise(string? type)
    {
        Diagnostic diagnostic = Assert.Single(Analyze(RuleIds.MC0011, "code", Enterprise, ColumnWithDefault(type, constant: 0)));

        Assert.Equal(Severity.Warning, diagnostic.Severity);
        Assert.DoesNotContain("\"edition\"", diagnostic.SafeAlternative);
    }

    [Theory]
    [InlineData(SqlServerEdition.Enterprise)]
    [InlineData(SqlServerEdition.Standard)]
    [InlineData(null)]
    public void Edition_IsWhatTheCodeSays(SqlServerEdition? edition)
    {
        SqlServerProfile profile = Assert.IsType<SqlServerProfile>(DbProvider.SqlServer(2022, edition));

        Assert.Equal((2022, edition), (profile.Version, profile.Edition));
    }

    private static void AssertFails(Diagnostic diagnostic)
    {
        Assert.Equal(Severity.Error, diagnostic.Severity);
        Assert.Contains("fails with error 1712", diagnostic.Message);
        Assert.Contains("Standard", diagnostic.Message);
        Assert.Contains("maintenance window", diagnostic.SafeAlternative);
    }

    private static void AssertOnlineOnly(string advice, string statement)
    {
        Assert.Contains(statement, advice);
        Assert.DoesNotContain("1712", advice);
        Assert.DoesNotContain("maintenance window", advice);
    }

    private static void AssertWindowOnly(string advice, string statement)
    {
        Assert.DoesNotContain(statement, advice);
        Assert.Contains("maintenance window", advice);
    }

    private static void AssertBoth(string advice, string statement)
    {
        Assert.Contains(statement, advice);
        Assert.Contains("error 1712", advice);
        Assert.Contains("maintenance window", advice);
    }

    private static IReadOnlyList<Diagnostic> AddWithSql(string type, string sql, SqlServerEdition? edition)
    {
        AddColumnOperation column = ColumnWithDefault(type, constant: null);
        column.DefaultValueSql = sql;
        return Analyze(RuleIds.MC0011, "code", edition, column);
    }

    private static AddColumnOperation ColumnWithDefault(string? type, object? constant) => new()
    {
        Table = "Orders",
        Name = "Extra",
        ClrType = typeof(object),
        ColumnType = type,
        IsNullable = false,
        DefaultValue = constant,
    };

    private static CreateIndexOperation Online(string table, string name) =>
        Build.Annotated(Build.CreateIndex(table, name), "SqlServer:Online", true);

    private static IReadOnlyList<Diagnostic> Analyze(
        string ruleId, string configuration, SqlServerEdition? edition, params MigrationOperation[] operations)
    {
        ProviderProfile provider = configuration == "code"
            ? DbProvider.SqlServer(2022, edition)
            : ConfigLoader.Parse(edition is null
                ? $$"""{ "provider": "{{configuration}}", "providerVersion": 2022 }"""
                : $$"""{ "provider": "{{configuration}}", "providerVersion": 2022, "edition": "{{edition.ToString()!.ToLowerInvariant()}}" }""").Provider;
        return Analyze(ruleId, new AnalysisContext(provider, ["Orders"]), operations);
    }

    private static IReadOnlyList<Diagnostic> Analyze(string ruleId, AnalysisContext context, params MigrationOperation[] operations) =>
        Analyze(ruleId, context, Build.MigrationOnEfCore(10, "001_Change", operations));

    private static IReadOnlyList<Diagnostic> Analyze(string ruleId, AnalysisContext context, MigrationInfo migration) =>
        new MigrationAnalyzer([MigrationAnalyzer.DefaultRules().Single(rule => rule.Id == ruleId)])
            .Analyze([migration], context).Diagnostics;
}
