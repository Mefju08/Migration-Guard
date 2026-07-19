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
