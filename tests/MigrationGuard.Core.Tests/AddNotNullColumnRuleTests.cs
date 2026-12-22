using MigrationGuard.Core.Tests.Support;

namespace MigrationGuard.Core.Tests;

public class AddNotNullColumnRuleTests
{
    private readonly AddNotNullColumnRule _rule = new();

    [Theory]
    [InlineData("now()")]
    [InlineData(" NOW( ) ")]
    [InlineData("(now())")]
    [InlineData("((CURRENT_TIMESTAMP))")]
    [InlineData("current_date")]
    [InlineData("transaction_timestamp()")]
    [InlineData("statement_timestamp()")]
    [InlineData("now() AT TIME ZONE 'utc'")]
    [InlineData("(CURRENT_TIMESTAMP  at time zone 'UTC')")]
    [InlineData("0")]
    [InlineData("-1.5")]
    [InlineData("true")]
    [InlineData("FALSE")]
    [InlineData("'new'")]
    [InlineData("'a ( b'")]
    [InlineData("('new'::text)")]
    [InlineData("'{}'::jsonb")]
    [InlineData("'{}' :: integer[]")]
    [InlineData("'{}'::int[]")]
    public void Analyze_DefaultEvaluatedOnce_OnPostgreSql_IsSilent(string expression) =>
        Assert.Empty(OnLargeTable(expression, 11));

    [Theory]
    [InlineData("clock_timestamp()")]
    [InlineData("GEN_RANDOM_UUID()")]
    [InlineData("(uuidv7())")]
    [InlineData("random()")]
    [InlineData("nextval('order_numbers')")]
    [InlineData("nextval('\"OrderNumbers\"'::regclass)")]
    public void Analyze_VolatileDefault_OnPostgreSql_SaysThatItRewrites(string expression)
    {
        Diagnostic diagnostic = Assert.Single(OnLargeTable(expression, 16));

        Assert.Equal(RuleIds.MC0011, diagnostic.RuleId);
        Assert.Equal(Severity.Warning, diagnostic.Severity);
        Assert.Contains("this rewrites the entire table", diagnostic.Message);
        Assert.Contains("set the default, backfill in batches", diagnostic.SafeAlternative);
        Assert.Contains("MC0004", diagnostic.SafeAlternative);
    }

    [Theory]
    [InlineData("now() + interval '1 day'")]
    [InlineData("(now()) + (now() - now())")]
    [InlineData("my_function()")]
    [InlineData("'x'::my_domain")]
    [InlineData("'it''s'")]
    [InlineData("now(), clock_timestamp()")]
    [InlineData("nextval(my_sequence())")]
    [InlineData("0\n+ random()")]
    [InlineData("(now()")]
    public void Analyze_OtherDefault_OnPostgreSql_SaysThatItMayRewrite(string expression) =>
        Assert.Contains("this may rewrite the entire table", Assert.Single(OnLargeTable(expression, 16)).Message);

    [Fact]
    public void Analyze_DefaultEvaluatedOnce_OnPostgreSql10_ReportsWarning() =>
        Assert.Contains("this rewrites the entire table", Assert.Single(OnLargeTable("now()", 10)).Message);

    private IEnumerable<Diagnostic> OnLargeTable(string defaultValueSql, int version) => _rule.Analyze(
        Build.Migration("001_Add", [Build.AddNotNullColumnWithDefault("users", "extra", sqlDefault: defaultValueSql)]),
        Build.PostgreSql(version, "users"));

    [Fact]
    public void Analyze_NotNullConstantDefault_OnPostgreSql16_IsSilent()
    {
        // Non-volatile default on PG 11+ is metadata-only -> safe.
        MigrationInfo migration = Build.Migration(
            "002_Add",
            [Build.AddNotNullColumnWithDefault("users", "score", constant: 0)]);

        Assert.Empty(_rule.Analyze(migration, Build.PostgreSql(16, "users")));
    }

    [Fact]
    public void Analyze_NotNullConstantDefault_OnPostgreSql10_ReportsWarning()
    {
        // Before PG 11 even a constant default rewrites the table.
        MigrationInfo migration = Build.Migration(
            "003_Add",
            [Build.AddNotNullColumnWithDefault("users", "score", constant: 0)]);

        Assert.Single(_rule.Analyze(migration, Build.PostgreSql(10, "users")));
    }

    [Fact]
    public void Analyze_ConstantDefault_OnSqlServer_ReportsWarning()
    {
        // Only an edition with the features of Enterprise does it without a rewrite, and the rule does not know the edition.
        MigrationInfo migration = Build.Migration(
            "004_Add",
            [Build.AddNotNullColumnWithDefault("users", "score", constant: 0)]);

        Assert.Single(_rule.Analyze(migration, Build.SqlServer(2022, "users")));
    }

    [Fact]
    public void Analyze_OnSmallTable_IsSilent()
    {
        MigrationInfo migration = Build.Migration(
            "005_Add",
            [Build.AddNotNullColumnWithDefault("audit", "score", constant: 0)]);

        Assert.Empty(_rule.Analyze(migration, Build.PostgreSql(10, "users")));
    }

    [Fact]
    public void Analyze_OnUnknownProvider_IsSilent()
    {
        MigrationInfo migration = Build.Migration(
            "006_Add",
            [Build.AddNotNullColumnWithDefault("users", "score", sqlDefault: "now()")]);

        Assert.Empty(_rule.Analyze(migration, new AnalysisContext(DbProvider.Unknown(), ["users"])));
    }
}
