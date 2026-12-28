using System.Text.RegularExpressions;
using MigrationGuard.Core.Tests.Support;

namespace MigrationGuard.Core.Tests;

public class RawSqlRuleTests
{
    private readonly RawSqlRule _rule = new();

    [Fact]
    public void Analyze_SqlOperation_ReportsInfo()
    {
        MigrationInfo migration = Build.Migration("001_Sql", [Build.Sql("ALTER TABLE foo SET (fillfactor = 70)")]);

        Diagnostic diagnostic = Assert.Single(_rule.Analyze(migration, Build.PostgreSql()));

        Assert.Equal(RuleIds.MC0010, diagnostic.RuleId);
        Assert.Equal(Severity.Info, diagnostic.Severity);
    }

    [Fact]
    public void Analyze_SqlWithCreateIndexNoConcurrently_AddsHint()
    {
        MigrationInfo migration = Build.Migration("002_Sql", [Build.Sql("CREATE INDEX ix_foo ON foo (bar)")]);

        Diagnostic diagnostic = Assert.Single(_rule.Analyze(migration, Build.PostgreSql()));

        Assert.Contains("CONCURRENTLY", diagnostic.Message);
    }

    [Fact]
    public void Analyze_SqlWithCreateUniqueIndexNoConcurrently_AddsHint()
    {
        // A plain CREATE UNIQUE INDEX blocks writes the same as CREATE INDEX — the hint must fire too.
        MigrationInfo migration = Build.Migration("005_Sql", [Build.Sql("CREATE UNIQUE INDEX ux_foo ON foo (bar)")]);

        Diagnostic diagnostic = Assert.Single(_rule.Analyze(migration, Build.PostgreSql()));

        Assert.Contains("CONCURRENTLY", diagnostic.Message);
    }

    [Theory]
    [InlineData("CREATE INDEX ix ON dbo.t (c)", " Hint: the SQL appears to CREATE INDEX without ONLINE = ON.")]
    [InlineData("CREATE UNIQUE  NONCLUSTERED INDEX ix ON dbo.t (c)", " Hint: the SQL appears to CREATE INDEX without ONLINE = ON.")]
    [InlineData("CREATE CLUSTERED INDEX ix ON dbo.t (c)", " Hint: the SQL appears to CREATE INDEX without ONLINE = ON.")]
    [InlineData("CREATE INDEX ix ON dbo.t (c) WITH (FILLFACTOR = 80, ONLINE=ON)", "")]
    [InlineData("CREATE PROCEDURE p AS BEGIN CREATE TABLE #t (c int); CREATE INDEX ix ON #t (c) END", "")]
    public void Analyze_CreateIndexOnSqlServer_NamesItsOwnOption(string sql, string hint)
    {
        // CONCURRENTLY is a word of PostgreSQL. SQL Server has ONLINE = ON, and Standard edition does not even have that.
        MigrationInfo migration = Build.Migration("013_Sql", [Build.Sql(sql)]);

        Assert.EndsWith("was not fully checked." + hint, Assert.Single(_rule.Analyze(migration, Build.SqlServer())).Message);
    }

    [Fact]
    public void Analyze_CreateIndexOnStandardEdition_OffersNoOption()
    {
        var context = new AnalysisContext(DbProvider.SqlServer(2022, SqlServerEdition.Standard));
        MigrationInfo migration = Build.Migration("014_Sql", [Build.Sql("CREATE INDEX ix ON dbo.t (c)")]);

        Assert.EndsWith(
            " Hint: the SQL appears to CREATE INDEX, which blocks writes until the index is built.",
            Assert.Single(_rule.Analyze(migration, context)).Message);
    }

    [Fact]
    public void Analyze_CreateIndexOnMySql_HasNoHint()
    {
        // MySQL builds it in place and lets others write (MC0003 is silent there, too).
        MigrationInfo migration = Build.Migration("015_Sql", [Build.Sql("CREATE INDEX ix ON t (c)")]);

        Assert.DoesNotContain("Hint", Assert.Single(_rule.Analyze(migration, Build.MySql())).Message);
        Assert.DoesNotContain("Hint", Assert.Single(_rule.Analyze(migration, Build.UnknownProvider())).Message);
    }

    [Fact]
    public void Analyze_ConcurrentIndexInsideATransaction_ReportsWithoutHint()
    {
        // The advice is CONCURRENTLY *with* suppressTransaction: inside a transaction PostgreSQL rejects it.
        MigrationInfo migration = Build.Migration("003_Sql", [Build.Sql("CREATE INDEX CONCURRENTLY ix_foo ON foo (bar)")]);

        Diagnostic diagnostic = Assert.Single(_rule.Analyze(migration, Build.PostgreSql()));

        Assert.Contains("(1 operation(s))", diagnostic.Message);
        Assert.DoesNotContain("Hint:", diagnostic.Message);
    }

    [Fact]
    public void Analyze_SeveralSqlOperations_ReportsOneFindingWithTheirCount()
    {
        MigrationInfo migration = Build.Migration("006_Sql",
        [
            Build.Sql("UPDATE a SET x = 1"),
            Build.Sql("UPDATE b SET x = 1"),
            Build.Sql("UPDATE c SET x = 1"),
        ]);

        Diagnostic diagnostic = Assert.Single(_rule.Analyze(migration, Build.PostgreSql()));

        Assert.Equal(
            "Raw SQL that MigrationGuard cannot analyze (3 operation(s)) — review it manually; " +
            "this migration was not fully checked.",
            diagnostic.Message);
    }

    [Fact]
    public void Analyze_HintAppliesWhenAnyCountedOperationNeedsIt()
    {
        MigrationInfo migration = Build.Migration("007_Sql",
        [
            Build.Sql("UPDATE a SET x = 1"),
            Build.Sql("CREATE INDEX ix_foo ON foo (bar)"),
        ]);

        Diagnostic diagnostic = Assert.Single(_rule.Analyze(migration, Build.PostgreSql()));

        Assert.Equal(
            "Raw SQL that MigrationGuard cannot analyze (2 operation(s)) — review it manually; " +
            "this migration was not fully checked. Hint: the SQL appears to CREATE INDEX without CONCURRENTLY.",
            diagnostic.Message);
    }

    /// <summary>The statements MC0003, MC0008 and MC0018 themselves recommend: following that advice
    /// must not trade one finding for another.</summary>
    [Theory]
    [InlineData("SET lock_timeout = '5s'", false)]                              // MC0008, PostgreSQL
    [InlineData("SET LOCK_TIMEOUT 5000", false)]                                // MC0008, SQL Server
    [InlineData("SET SESSION lock_wait_timeout = 5", false)]                    // MC0008, MySQL
    [InlineData("SET LOCAL lock_timeout TO '5s'", false)]
    [InlineData("set lock_timeout='5s'", false)]
    [InlineData("SET lock_timeout = '5s';\n", false)]
    [InlineData("-- fail fast\nSET lock_timeout = '5s'; -- five seconds", false)]
    [InlineData("SET lock_timeout = '5s' /* five seconds */", false)]
    [InlineData("CREATE INDEX CONCURRENTLY ix ON t (c);\n", true)]              // MC0003
    [InlineData("CREATE UNIQUE INDEX CONCURRENTLY ux ON t (c)", true)]
    [InlineData("create  index\n  concurrently ix on t (c)", true)]
    [InlineData("DROP INDEX CONCURRENTLY ix", true)]                            // MC0018
    [InlineData("CREATE INDEX CONCURRENTLY ix ON t ((data #>> '{a}'));", true)] // '#' is an operator here
    [InlineData("SET lock_timeout = '5s'; DROP INDEX CONCURRENTLY ix;", true)]
    public void Analyze_OnlyTheToolsOwnAdvice_IsSilent(string sql, bool suppressTransaction)
    {
        MigrationInfo migration = Build.Migration("008_Sql", [Build.Sql(sql, suppressTransaction)]);

        Assert.Empty(_rule.Analyze(migration, Build.PostgreSql()));
    }

    [Fact]
    public void Analyze_TheSqlQuotedInTheLockTimeoutAdvice_IsSilent()
    {
        // The advice text and the recognizer live apart; rewording one must not bring the finding back.
        foreach (ProviderProfile provider in new[]
                 { DbProvider.PostgreSql(17), DbProvider.SqlServer(2022), DbProvider.MySql(8) })
        {
            Match quoted = Regex.Match(provider.LockTimeoutRecommendation!, @"migrationBuilder\.Sql\(""([^""]+)""");
            Assert.True(quoted.Success, provider.LockTimeoutRecommendation);
            MigrationInfo migration = Build.Migration("012_Sql", [Build.Sql(quoted.Groups[1].Value)]);

            Assert.Empty(_rule.Analyze(migration, new AnalysisContext(provider)));
        }
    }

    [Theory]
    [InlineData("SET lock_timeout = '5s'; UPDATE t SET x = 1", false)]
    [InlineData("SET LOCK_TIMEOUT 5000\nUPDATE t SET x = 1", false)]            // T-SQL needs no semicolon
    [InlineData("SET SESSION lock_wait_timeout = 5, foreign_key_checks = 0", false)]
    [InlineData("SET lock_wait_timeout = 5; /*!50000 DROP TABLE t */", false)]  // MySQL runs this comment
    [InlineData("SET lock_wait_timeout = 5 /*M!100100 , foreign_key_checks = 0 */", false)] // so does MariaDB
    [InlineData("SET lock_timeout_extra = 5", false)]
    [InlineData("SET search_path = 'x'", false)]
    [InlineData("DROP INDEX CONCURRENTLY ix", false)]                           // cannot run in a transaction
    [InlineData("CREATE INDEX CONCURRENTLYX ON t (c)", true)]
    [InlineData("CREATE INDEX CONCURRENTLY ix ON t ((data #>> '{a}')); UPDATE t SET x = 1", true)]
    [InlineData("SELECT 'CREATE INDEX CONCURRENTLY'", true)]
    [InlineData("-- CREATE INDEX CONCURRENTLY ix ON t (c)", true)]
    [InlineData("ALTER TABLE t ADD CONSTRAINT c CHECK (x > 0) NOT VALID", false)] // MC0012 advice: not recognizable
    [InlineData("", false)]
    [InlineData(" ;\n", false)]
    public void Analyze_AnythingElse_IsReported(string sql, bool suppressTransaction)
    {
        MigrationInfo migration = Build.Migration("009_Sql", [Build.Sql(sql, suppressTransaction)]);

        Diagnostic diagnostic = Assert.Single(_rule.Analyze(migration, Build.PostgreSql()));

        Assert.Contains("(1 operation(s))", diagnostic.Message);
    }

    [Fact]
    public void Analyze_AdviceNextToOtherSql_CountsOnlyTheOtherSql()
    {
        MigrationInfo migration = Build.Migration("010_Sql",
        [
            Build.Sql("SET lock_timeout = '5s'"),
            Build.Sql("CREATE INDEX CONCURRENTLY ix ON t (c)", suppressTransaction: true),
            Build.Sql("UPDATE t SET x = 1"),
        ]);

        Diagnostic diagnostic = Assert.Single(_rule.Analyze(migration, Build.PostgreSql()));

        Assert.Contains("(1 operation(s))", diagnostic.Message);
    }

    [Fact]
    public void Analyze_SqlOnlyInDown_IsSilent()
    {
        MigrationInfo migration = Build.Migration("011_Sql", [], [Build.Sql("UPDATE t SET x = 1")]);

        Assert.Empty(_rule.Analyze(migration, Build.PostgreSql()));
    }

    [Fact]
    public void Analyze_NoSqlOperation_IsSilent()
    {
        MigrationInfo migration = Build.Migration("004_NoSql", [Build.AddColumn("Users", "Age")]);

        Assert.Empty(_rule.Analyze(migration, Build.PostgreSql()));
    }
}
