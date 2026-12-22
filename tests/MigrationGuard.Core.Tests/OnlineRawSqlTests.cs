using Microsoft.EntityFrameworkCore.Migrations.Operations;
using MigrationGuard.Core.Tests.Support;

namespace MigrationGuard.Core.Tests;

/// <summary>
/// The raw SQL with ONLINE = ON that MC0003, MC0004, MC0005 and MC0015 advise on SQL Server does not cost another
/// finding (MC0010). Every shape was measured by the lock lab.
/// </summary>
public class OnlineRawSqlTests
{
    private const string Index = "CREATE INDEX ix_orders_note ON orders (note) WITH (ONLINE = ON)";
    private const string Column = "ALTER TABLE orders ALTER COLUMN note nvarchar(100) NOT NULL WITH (ONLINE = ON)";
    private const string Constraint = "ALTER TABLE orders ADD CONSTRAINT uq_orders_code UNIQUE (code) WITH (ONLINE = ON)";

    public static TheoryData<string> Advices =>
    [
        Index,
        Column,
        Constraint,
        "create unique index [IX a] on [dbo].[Orders] ([Note] DESC, \"Code\") with(online=on);\n",
        "CREATE UNIQUE INDEX ix ON orders (code) WHERE [code] IS NOT NULL WITH (ONLINE = ON)",
        "CREATE NONCLUSTERED INDEX ix ON orders (note)\nINCLUDE (code, quantity)\nWITH (ONLINE = ON)",
        "ALTER TABLE dbo.orders ALTER COLUMN value decimal(18, 2) NULL WITH (ONLINE = ON)",
        "ALTER TABLE orders ALTER COLUMN value nvarchar(max) NOT NULL WITH (ONLINE = ON)",
        "-- widen the key\nALTER TABLE orders ALTER COLUMN id bigint NOT NULL WITH (ONLINE = ON);",
        $"SET LOCK_TIMEOUT 5000; {Index}",
        $"{Index} -- 20 minutes on production\n",
    ];

    [Theory]
    [MemberData(nameof(Advices))]
    public void Advice_AloneOrOutsideOfTheTransaction_IsSilent(string sql)
    {
        foreach (SqlServerEdition? edition in new SqlServerEdition?[] { null, SqlServerEdition.Enterprise })
        {
            Assert.Equal(0, CountedBy(SqlServer(edition), Build.Sql(sql)));
            Assert.Equal(0, CountedBy(SqlServer(edition), Build.Sql(sql, suppressTransaction: true)));
        }
    }

    [Theory]
    [MemberData(nameof(Advices))]
    public void Advice_WhereItFails_IsReported(string sql)
    {
        // Standard has no online operations, and nobody gave this advice there or on another database.
        Assert.Equal(1, CountedBy(SqlServer(SqlServerEdition.Standard), Build.Sql(sql, suppressTransaction: true)));
        Assert.Equal(1, CountedBy(DbProvider.PostgreSql(17), Build.Sql(sql, suppressTransaction: true)));
        Assert.Equal(1, CountedBy(DbProvider.Unknown(), Build.Sql(sql, suppressTransaction: true)));
    }

    [Fact]
    public void ColumnChange_BeforeSqlServer2016_IsReported()
    {
        ProviderProfile server = DbProvider.SqlServer(2014, SqlServerEdition.Enterprise);

        Assert.Equal(1, CountedBy(server, Build.Sql(Column)));
        Assert.Equal(0, CountedBy(server, Build.Sql(Index)));
        Assert.Equal(0, CountedBy(server, Build.Sql(Constraint)));
    }

    [Theory]
    [InlineData($"{Index}; UPDATE orders SET note = ''")]
    [InlineData($"UPDATE orders SET note = ''; {Index}")]
    [InlineData($"{Index}\nUPDATE orders SET note = ''")]                                    // T-SQL needs no semicolon
    [InlineData($"{Index} -- done\nUPDATE orders SET note = ''")]
    [InlineData("CREATE INDEX a ON orders (note) CREATE INDEX b ON orders (code) WITH (ONLINE = ON)")]
    [InlineData("CREATE INDEX a ON orders (note) DELETE FROM orders WHERE code IS NOT NULL WITH (ONLINE = ON)")]
    [InlineData("ALTER TABLE orders DROP COLUMN note ALTER TABLE orders ALTER COLUMN id bigint NOT NULL WITH (ONLINE = ON)")]
    [InlineData("CREATE CLUSTERED INDEX ix ON orders (note) WITH (ONLINE = ON)")]
    [InlineData("CREATE INDEX ix ON orders (note) WITH (ONLINE = OFF)")]
    [InlineData("CREATE INDEX ix ON orders (note) WITH (ONLINE = ON, DROP_EXISTING = ON)")]
    [InlineData("CREATE INDEX ix ON orders (note) -- WITH (ONLINE = ON)")]
    [InlineData("CREATE INDEX ix ON orders (note)")]
    [InlineData("ALTER TABLE orders ALTER COLUMN note nvarchar(100) WITH (ONLINE = ON)")]    // makes the column nullable
    [InlineData("ALTER TABLE orders ADD CONSTRAINT pk PRIMARY KEY (id) WITH (ONLINE = ON)")]
    [InlineData("DROP INDEX ix ON orders WITH (ONLINE = ON)")]
    public void AnythingElse_IsReported(string sql)
    {
        Assert.Equal(1, CountedBy(SqlServer(null), Build.Sql(sql)));
        Assert.Equal(1, CountedBy(SqlServer(null), Build.Sql(sql, suppressTransaction: true)));
    }

    [Theory]
    [InlineData(Index)]
    [InlineData(Column)]
    [InlineData(Constraint)]
    public void Advice_AfterAnOperationThatKeepsALock_IsReportedUnlessItLeavesTheTransaction(string sql)
    {
        // The advice says "alone in its migration": others wait for the earlier lock during the whole online work.
        Assert.Equal(1, CountedBy(SqlServer(null), Build.AddColumn("Orders", "Extra"), Build.Sql(sql)));
        Assert.Equal(0, CountedBy(SqlServer(null), Build.AddColumn("Orders", "Extra"), Build.Sql(sql, suppressTransaction: true)));
        Assert.Equal(0, CountedBy(SqlServer(null), Build.CreateTable("Notes"), Build.Sql(sql)));
    }

    [Fact]
    public void TwoAdvicesInOneTransaction_TheSecondIsReported()
    {
        Assert.Equal(1, CountedBy(SqlServer(null), Build.Sql(Column), Build.Sql(Index)));
        Assert.Equal(0, CountedBy(SqlServer(null), Build.Sql(Column, suppressTransaction: true), Build.Sql(Index, suppressTransaction: true)));

        // Nobody measured several online statements in one batch.
        Assert.Equal(1, CountedBy(SqlServer(null), Build.Sql($"{Column}; {Index}")));
        Assert.Equal(1, CountedBy(SqlServer(null), Build.Sql($"{Column}; {Index}", suppressTransaction: true)));
    }

    /// <summary>Not being reported does not mean that it holds no lock: the online work ends with one.</summary>
    [Theory]
    [InlineData(Index)]
    [InlineData(Column)]
    [InlineData(Constraint)]
    public void Advice_BeforeAnOnlineIndex_StillKeepsItsLock(string sql)
    {
        CreateIndexOperation index = Build.Annotated(Build.CreateIndex("Orders", "IX_Orders_Code"), "SqlServer:Online", true);

        Assert.Single(Report(SqlServer(null), Build.Sql(sql), index).Diagnostics, d => d.RuleId == RuleIds.MC0003);
        Assert.DoesNotContain(
            Report(SqlServer(null), Build.Sql(sql, suppressTransaction: true), index).Diagnostics, d => d.RuleId == RuleIds.MC0003);
    }

    /// <summary>The operations MC0010 counts, which are also those the coverage line counts.</summary>
    private static int CountedBy(ProviderProfile provider, params MigrationOperation[] operations)
    {
        AnalysisResult report = Report(provider, operations);
        Diagnostic? notice = report.Diagnostics.SingleOrDefault(d => d.RuleId == RuleIds.MC0010);

        Assert.Equal(report.UnanalyzedSqlCount > 0, notice is not null);
        if (notice is not null)
            Assert.Contains($"({report.UnanalyzedSqlCount} operation(s))", notice.Message);
        return report.UnanalyzedSqlCount;
    }

    private static AnalysisResult Report(ProviderProfile provider, params MigrationOperation[] operations) =>
        MigrationAnalyzer.CreateDefault().Analyze([Build.MigrationOnEfCore(10, "001_Change", operations)], new AnalysisContext(provider));

    private static ProviderProfile SqlServer(SqlServerEdition? edition) => DbProvider.SqlServer(2022, edition);
}
