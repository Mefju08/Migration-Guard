using Microsoft.EntityFrameworkCore.Migrations.Operations;
using MigrationGuard.Core.Tests.Support;

namespace MigrationGuard.Core.Tests;

public class DataAndSchemaRuleTests
{
    private readonly DataAndSchemaRule _rule = new();

    [Fact]
    public void Analyze_UpdateDataMixedWithSchemaChange_ReportsWarning()
    {
        MigrationInfo migration = Build.Migration(
            "001_Mixed",
            [Build.AddColumn("Users", "Age"), Build.UpdateData("Users")]);

        Diagnostic diagnostic = Assert.Single(_rule.Analyze(migration, Build.PostgreSql()));

        Assert.Equal(RuleIds.MC0007, diagnostic.RuleId);
        Assert.Equal(Severity.Warning, diagnostic.Severity);
    }

    [Fact]
    public void Analyze_SqlUpdateMixedWithSchemaChange_ReportsWarning()
    {
        MigrationInfo migration = Build.Migration(
            "002_Mixed",
            [Build.AddColumn("Users", "Age"), Build.Sql("UPDATE \"Users\" SET \"Age\" = 0")]);

        Assert.Single(_rule.Analyze(migration, Build.PostgreSql()));
    }

    [Fact]
    public void Analyze_IsProviderAgnostic_FiresOnUnknownProvider()
    {
        MigrationInfo migration = Build.Migration(
            "003_Mixed",
            [Build.AddColumn("Users", "Age"), Build.UpdateData("Users")]);

        Assert.Single(_rule.Analyze(migration, Build.UnknownProvider()));
    }

    [Fact]
    public void Analyze_OnlySchemaChanges_IsSilent()
    {
        MigrationInfo migration = Build.Migration("004_Schema", [Build.AddColumn("Users", "Age")]);

        Assert.Empty(_rule.Analyze(migration, Build.PostgreSql()));
    }

    [Fact]
    public void Analyze_StandaloneDataChange_ReportsWarningAboutTheTransaction()
    {
        // A backfill alone still holds row locks for the whole migration transaction.
        MigrationInfo migration = Build.Migration("005_Data", [Build.UpdateData("Users")]);

        Diagnostic diagnostic = Assert.Single(_rule.Analyze(migration, Build.PostgreSql()));

        Assert.Equal(RuleIds.MC0007, diagnostic.RuleId);
        Assert.Equal(Severity.Warning, diagnostic.Severity);
        Assert.DoesNotContain("schema", diagnostic.Message);
    }

    [Fact]
    public void Analyze_DataChangeMixedWithSchema_MentionsSchemaLocks()
    {
        MigrationInfo migration = Build.Migration(
            "006_Mixed",
            [Build.AddColumn("Users", "Age"), Build.UpdateData("Users")]);

        Diagnostic diagnostic = Assert.Single(_rule.Analyze(migration, Build.PostgreSql()));

        Assert.Contains("schema locks", diagnostic.Message);
    }

    [Fact]
    public void Analyze_SchemaChangeInAnotherTransaction_IsNotMentioned()
    {
        // The statement in the middle commits what was before it, so the UPDATE holds no schema lock.
        MigrationInfo migration = Build.Migration(
            "014_Split",
            [Build.AddColumn("Users", "Age"), Build.Sql("CREATE INDEX CONCURRENTLY ix ON users (age)", suppressTransaction: true), Build.UpdateData("Users")]);

        Assert.DoesNotContain("schema", Assert.Single(_rule.Analyze(migration, Build.PostgreSql())).Message);
    }

    [Fact]
    public void Analyze_SecondDataChangeIsMixedWithSchema_ReportsThatOne()
    {
        UpdateDataOperation alone = Build.UpdateData("Users");
        UpdateDataOperation mixed = Build.UpdateData("Users");
        var location = new SourceLocation("m.cs", 20);
        var migration = new MigrationInfo(
            "015_Split",
            [alone, Build.Sql("VACUUM users", suppressTransaction: true), Build.AddColumn("Users", "Age"), mixed],
            [],
            operationLocations: new Dictionary<MigrationOperation, SourceLocation> { [alone] = new("m.cs", 10), [mixed] = location });

        Diagnostic diagnostic = Assert.Single(_rule.Analyze(migration, Build.PostgreSql()));

        Assert.Contains("schema locks", diagnostic.Message);
        Assert.Equal(location, diagnostic.Location);
    }

    [Fact]
    public void Analyze_DataChangeOutsideTheTransaction_DoesNotSayThatItHoldsLocksUntilTheEnd()
    {
        MigrationInfo migration = Build.Migration(
            "016_Batches", [Build.AddColumn("Users", "Age"), Build.Sql("UPDATE users SET age = 1 WHERE id < 1000", suppressTransaction: true)]);

        Diagnostic diagnostic = Assert.Single(_rule.Analyze(migration, Build.PostgreSql()));

        Assert.Contains("outside of the transaction", diagnostic.Message);
        Assert.DoesNotContain("whole transaction", diagnostic.Message);
    }

    [Fact]
    public void Analyze_DataChangesInsideAndOutsideTheTransaction_ReportsTheOneInside()
    {
        MigrationInfo migration = Build.Migration(
            "017_Both", [Build.Sql("UPDATE users SET age = 1 WHERE id < 1000", suppressTransaction: true), Build.UpdateData("Users")]);

        Assert.Contains("whole transaction", Assert.Single(_rule.Analyze(migration, Build.PostgreSql())).Message);
    }

    [Fact]
    public void Analyze_PendingMigrationsOnEfCore9_NamesTheMigrationWithTheSchemaChange()
    {
        MigrationInfo[] migrations =
        [
            Build.MigrationOnEfCore(9, "001_AddAge", Build.AddColumn("Users", "Age")),
            Build.MigrationOnEfCore(9, "002_Backfill", Build.UpdateData("Users")),
        ];

        Diagnostic together = AnalyzeAll(migrations, deployedTogether: true);
        Diagnostic unknown = AnalyzeAll(migrations, deployedTogether: false);

        Assert.Equal("002_Backfill", together.MigrationId);
        Assert.Equal(Severity.Warning, together.Severity);
        Assert.Contains("001_AddAge", together.Message);
        Assert.Contains("EF Core 9", together.Message);
        Assert.Contains("schema locks are held until all of them are done", together.Message);
        Assert.DoesNotContain("001_AddAge", unknown.Message);
    }

    [Fact]
    public void Analyze_PendingMigrationsOnEfCore9_StatementOutsideTheTransactionSeparatesThem()
    {
        MigrationInfo[] migrations =
        [
            Build.MigrationOnEfCore(9, "001_AddAge", Build.AddColumn("Users", "Age")),
            Build.MigrationOnEfCore(9, "002_Split", Build.AddColumn("Users", "Score"), Build.Sql("VACUUM users", suppressTransaction: true), Build.UpdateData("Users")),
            Build.MigrationOnEfCore(9, "003_Backfill", Build.UpdateData("Users")),
        ];

        AnalysisResult result = new MigrationAnalyzer([_rule])
            .Analyze(migrations, Build.PostgreSql(), new AnalysisOptions { DeployedTogether = true });

        Assert.Equal(["002_Split", "003_Backfill"], result.Diagnostics.Select(d => d.MigrationId));
        Assert.All(result.Diagnostics, d => Assert.DoesNotContain("schema", d.Message));
    }

    [Fact]
    public void Analyze_PendingMigrationsOnEfCore10_NamesNoOtherMigration()
    {
        Diagnostic diagnostic = AnalyzeAll(
            [Build.MigrationOnEfCore(10, "001_AddAge", Build.AddColumn("Users", "Age")), Build.MigrationOnEfCore(10, "002_Backfill", Build.UpdateData("Users"))],
            deployedTogether: true);

        Assert.DoesNotContain("001_AddAge", diagnostic.Message);
    }

    [Fact]
    public void Analyze_PendingMigrationsOnEfCore9_MixedInBoth_NamesBoth()
    {
        Diagnostic diagnostic = AnalyzeAll(
            [
                Build.MigrationOnEfCore(9, "001_AddAge", Build.AddColumn("Users", "Age")),
                Build.MigrationOnEfCore(9, "002_Backfill", Build.AddColumn("Users", "Score"), Build.UpdateData("Users")),
            ],
            deployedTogether: true);

        Assert.Contains("\"001_AddAge\" and of this migration", diagnostic.Message);
    }

    [Fact]
    public void Analyze_DataChangeBeforeTheSchemaChange_HoldsNoSchemaLock()
    {
        // Locks are taken one after another, so the UPDATE is done before the first schema lock.
        MigrationInfo migration = Build.Migration("018_Before", [Build.UpdateData("Users"), Build.AddColumn("Users", "Age")]);

        foreach (AnalysisContext context in new[] { Build.PostgreSql(), Build.SqlServer() })
        {
            string message = Assert.Single(_rule.Analyze(migration, context)).Message;
            Assert.DoesNotContain("schema", message);
            Assert.Contains("row locks for the whole transaction", message);
        }
    }

    [Fact]
    public void Analyze_PendingMigrationsOnEfCore9_SchemaChangeInTheNextOne_IsNotMentioned()
    {
        AnalysisResult result = new MigrationAnalyzer([_rule]).Analyze(
            [
                Build.MigrationOnEfCore(9, "001_Backfill", Build.UpdateData("Users")),
                Build.MigrationOnEfCore(9, "002_AddAge", Build.AddColumn("Users", "Age")),
            ],
            Build.PostgreSql(),
            new AnalysisOptions { DeployedTogether = true });

        Assert.DoesNotContain("schema", Assert.Single(result.Diagnostics).Message);
    }

    [Fact]
    public void Analyze_OnlyNewTablesChangeBefore_HoldsNoSchemaLock()
    {
        MigrationInfo migration = Build.Migration("019_New", [Build.CreateTable("Kinds"), Build.UpdateData("Users")]);

        Assert.DoesNotContain("schema", Assert.Single(_rule.Analyze(migration, Build.PostgreSql())).Message);
    }

    [Fact]
    public void Analyze_NewTableWithAForeignKeyToAnExistingOne_HoldsItsLock()
    {
        CreateTableOperation orders = Build.CreateTable("Orders");
        orders.ForeignKeys.Add(Build.AddForeignKey("Orders", "FK_Orders_Users", "Users"));
        MigrationInfo migration = Build.Migration("020_Parent", [orders, Build.UpdateData("Orders")]);

        Assert.Contains("schema locks", Assert.Single(_rule.Analyze(migration, Build.PostgreSql())).Message);
    }

    [Fact]
    public void Analyze_DataChangeOnATableOfTheSameMigration_IsReportedOnlyWhileItHoldsAnotherLock()
    {
        MigrationInfo alone = Build.Migration("021_NewTable", [Build.CreateTable("Kinds"), Build.UpdateData("Kinds")]);
        MigrationInfo locked = Build.Migration(
            "022_NewTable", [Build.CreateTable("Kinds"), Build.AddColumn("Users", "Age"), Build.UpdateData("Kinds")]);

        Assert.All(new[] { Build.PostgreSql(), Build.SqlServer() }, context => Assert.Empty(_rule.Analyze(alone, context)));
        Assert.Contains("schema locks", Assert.Single(_rule.Analyze(locked, Build.PostgreSql())).Message);
    }

    [Fact]
    public void Analyze_SecondDataChangeHoldsTheSchemaLock_ReportsThatOne()
    {
        UpdateDataOperation first = Build.UpdateData("Users");
        UpdateDataOperation second = Build.UpdateData("Users");
        var location = new SourceLocation("m.cs", 20);
        var migration = new MigrationInfo(
            "023_Between",
            [first, Build.AddColumn("Users", "Age"), second],
            [],
            operationLocations: new Dictionary<MigrationOperation, SourceLocation> { [first] = new("m.cs", 10), [second] = location });

        Diagnostic diagnostic = Assert.Single(_rule.Analyze(migration, Build.SqlServer()));

        Assert.Contains("schema locks", diagnostic.Message);
        Assert.Equal(location, diagnostic.Location);
    }

    public static TheoryData<MigrationOperation[]> MixedOnMySql =>
    [
        [Build.AddColumn("Users", "Age"), Build.UpdateData("Users")],
        [Build.UpdateData("Users"), Build.AddColumn("Users", "Age")],
        [Build.CreateTable("Kinds"), Build.UpdateData("Users")],
    ];

    [Theory]
    [MemberData(nameof(MixedOnMySql))]
    public void Analyze_MixedOnMySql_SaysThatNothingIsRolledBack(MigrationOperation[] up)
    {
        // MySQL commits before and after every schema change, so no lock of one is held.
        Diagnostic diagnostic = Assert.Single(_rule.Analyze(Build.Migration("024_MySql", up), Build.MySql()));

        Assert.Equal(Severity.Warning, diagnostic.Severity);
        Assert.DoesNotContain("schema locks", diagnostic.Message);
        Assert.Contains("MySQL commits at every schema change", diagnostic.Message);
        Assert.Contains("the next deployment runs them again", diagnostic.Message);
    }

    [Fact]
    public void Analyze_DataChangeInTheBodyOfARoutine_OnSqlServer()
    {
        // From the corpus: creating a procedure changes no data. Its body ends with the batch.
        const string procedure = "-- maintenance\nCREATE OR ALTER PROCEDURE dbo.Purge AS\nBEGIN\n  SET NOCOUNT ON;\n  DELETE FROM dbo.Log;\nEND";

        Assert.Empty(_rule.Analyze(Build.Migration("025_Body", [Build.Sql(procedure)]), Build.SqlServer()));
        Assert.Single(_rule.Analyze(Build.Migration("026_After", [Build.Sql(procedure + "\r\nGO\r\nUPDATE dbo.Log SET Kind = 1")]), Build.SqlServer()));
    }

    private Diagnostic AnalyzeAll(MigrationInfo[] migrations, bool deployedTogether) =>
        Assert.Single(new MigrationAnalyzer([_rule])
            .Analyze(migrations, Build.PostgreSql(), new AnalysisOptions { DeployedTogether = deployedTogether })
            .Diagnostics);

    [Fact]
    public void Analyze_NoDataChange_IsSilent()
    {
        MigrationInfo migration = Build.Migration("007_Schema", [Build.CreateIndex("Users", "IX_Users_Age", "Age")]);

        Assert.Empty(_rule.Analyze(migration, Build.PostgreSql()));
    }

    [Theory]
    // The keyword appears inside DDL, never as a statement of its own — must not be read as a data change.
    [InlineData("ALTER TABLE \"Orders\" ADD CONSTRAINT fk FOREIGN KEY (x) REFERENCES y(id) ON DELETE CASCADE")]
    [InlineData("CREATE TRIGGER t AFTER UPDATE ON \"Orders\" EXECUTE FUNCTION f()")]
    [InlineData("ALTER TABLE \"Orders\" ADD CONSTRAINT fk FOREIGN KEY (x) REFERENCES y(id) ON UPDATE CASCADE")]
    public void Analyze_SqlMentioningKeywordInsideDdl_IsSilent(string sql)
    {
        MigrationInfo migration = Build.Migration("008_Ddl", [Build.Sql(sql)]);

        Assert.Empty(_rule.Analyze(migration, Build.PostgreSql()));
    }

    [Theory]
    [InlineData("UPDATE \"Users\" SET \"Age\" = 0")]
    [InlineData("DELETE FROM \"Users\" WHERE \"Age\" IS NULL")]
    [InlineData("SET lock_timeout = '5s'; UPDATE \"Users\" SET \"Age\" = 0")]
    public void Analyze_SqlStatementThatIsADataChange_ReportsWarning(string sql)
    {
        MigrationInfo migration = Build.Migration("009_Data", [Build.Sql(sql)]);

        Assert.Single(_rule.Analyze(migration, Build.PostgreSql()));
    }

    [Theory]
    // The keyword sits inside a single-quoted literal — a ; in the literal must not fabricate a statement.
    [InlineData("INSERT INTO \"Log\" (\"Note\") VALUES ('done; UPDATE next batch')")]
    [InlineData("INSERT INTO \"Log\" (\"Note\") VALUES ('it''s done; DELETE later')")]
    [InlineData("COMMENT ON TABLE \"Users\" IS 'audit; UPDATE policy applies'")]
    public void Analyze_KeywordInsideStringLiteral_IsSilent(string sql)
    {
        MigrationInfo migration = Build.Migration("010_Literal", [Build.Sql(sql)]);

        Assert.Empty(_rule.Analyze(migration, Build.PostgreSql()));
    }

    [Theory]
    // A ; inside a PostgreSQL dollar-quoted body ($$ / $tag$) must not fabricate a UPDATE/DELETE statement.
    [InlineData("CREATE FUNCTION touch() RETURNS trigger AS $$ BEGIN PERFORM 1; UPDATE counters SET n = n + 1; END $$ LANGUAGE plpgsql")]
    [InlineData("DO $body$ BEGIN PERFORM 1; DELETE FROM stale; END $body$")]
    public void Analyze_KeywordInsideDollarQuotedBody_IsSilent(string sql)
    {
        MigrationInfo migration = Build.Migration("012_Dollar", [Build.Sql(sql)]);

        Assert.Empty(_rule.Analyze(migration, Build.PostgreSql()));
    }

    [Fact]
    public void Analyze_DataChangeAfterMySqlHashComment_StillReportsWarning()
    {
        // MySQL '#' line comment before a real DELETE — the comment must not mask the data change.
        MigrationInfo migration = Build.Migration(
            "013_Hash",
            [Build.Sql("# cleanup after rollout\nDELETE FROM sessions WHERE expired = 1")]);

        Assert.Single(_rule.Analyze(migration, Build.MySql()));
    }

    [Theory]
    // Control group: literals and comments around a REAL data statement must not mask it.
    [InlineData("INSERT INTO \"Log\" VALUES ('x; y'); UPDATE \"Users\" SET \"Age\" = 0")]
    [InlineData("/* setup; notes */ UPDATE \"Users\" SET \"Age\" = 0")]
    [InlineData("UPDATE \"Users\" SET \"Note\" = 'it''s; fine'")]
    public void Analyze_RealDataChangeAroundLiteralsAndComments_StillReportsWarning(string sql)
    {
        MigrationInfo migration = Build.Migration("011_Data", [Build.Sql(sql)]);

        Assert.Single(_rule.Analyze(migration, Build.PostgreSql()));
    }
}
