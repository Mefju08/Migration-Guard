using Microsoft.EntityFrameworkCore.Migrations.Operations;
using MigrationGuard.Core.Tests.Support;

namespace MigrationGuard.Core.Tests;

/// <summary>What the lock rules say about SQL Server. The lock lab measured every one of these facts.</summary>
public class SqlServerLockRulesTests
{
    [Theory]
    [InlineData("int", "bigint")]
    [InlineData("nvarchar(50)", "nvarchar(max)")]
    [InlineData("nvarchar(max)", "nvarchar(100)")]
    [InlineData("nvarchar(100)", "nvarchar(80)")]          // measured with other lengths, the class is the same
    [InlineData("varchar(20)", "nvarchar(20)")]
    [InlineData("decimal(10,2)", "decimal(18,2)")]
    [InlineData("decimal(18,2)", "decimal(18,4)")]
    [InlineData("decimal(10,2)", "numeric(10,2)")]
    [InlineData("real", "float")]
    [InlineData("datetime", "datetime2(3)")]
    [InlineData("datetime2(3)", "datetime2")]
    [InlineData("int", "nvarchar(max)")]
    public void TypeChange_OfAMeasuredClass_IsAnError(string oldType, string newType)
    {
        Diagnostic diagnostic = Assert.Single(ChangeType(oldType, newType));

        Assert.Equal(Severity.Error, diagnostic.Severity);
        Assert.Contains("reads or rewrites the whole table under a schema modification (Sch-M) lock", diagnostic.Message);
    }

    [Theory]
    [InlineData("nvarchar(50)", "nvarchar(100)")]
    [InlineData("varchar(50)", "VARCHAR(4000)")]
    [InlineData("varbinary(50)", "varbinary(100)")]
    [InlineData("int", "integer")]
    [InlineData("decimal", "decimal(18, 0)")]
    [InlineData("decimal(10,2)", "decimal(10, 2)")]
    [InlineData("datetime2", "datetime2(7)")]
    [InlineData("float", "float(53)")]
    [InlineData("real", "float(24)")]
    [InlineData("ntext", "nvarchar(max)")]
    [InlineData("text", "varchar(max)")]
    [InlineData("image", "varbinary(max)")]
    public void TypeChange_OfMetadataOnly_IsSilent(string oldType, string newType) =>
        Assert.Empty(ChangeType(oldType, newType));

    [Theory]
    [InlineData("char(10)", "varchar(20)")]
    [InlineData("nvarchar(max)", "int")]
    [InlineData("int", "sql_variant")]
    [InlineData("dbo.PhoneNumber", "nvarchar(50)")]
    [InlineData("nvarchar(50) COLLATE Latin1_General_CI_AS", "nvarchar(100)")]
    [InlineData("nvarchar(x)", "nvarchar(100)")]
    public void TypeChange_NobodyMeasured_IsAWarning(string oldType, string newType)
    {
        Diagnostic diagnostic = Assert.Single(ChangeType(oldType, newType));

        Assert.Equal(Severity.Warning, diagnostic.Severity);
        Assert.Contains("may read or rewrite the whole table", diagnostic.Message);
    }

    [Theory]
    [InlineData(typeof(int), typeof(long), Severity.Error)]            // int -> bigint
    [InlineData(typeof(int), typeof(DayOfWeek), Severity.Warning)]     // an enum may have a converter
    [InlineData(typeof(string), typeof(string), null)]                 // nothing says that the type changes
    public void TypeChange_WithoutColumnTypes_UsesTheDefaultsOfTheProvider(Type oldClr, Type newClr, Severity? expected) =>
        Assert.Equal(expected, Analyze(RuleIds.MC0005, Build.AlterColumnType("Orders", "Value", oldClr, newClr)).SingleOrDefault()?.Severity);

    [Theory]
    [InlineData(2016, true)]
    [InlineData(2014, false)]
    public void TypeChange_AdvisesOnlineOnlyWhereTheServerHasIt(int version, bool online)
    {
        string advice = Assert.Single(Analyze(
            RuleIds.MC0005, Build.SqlServer(version), Build.AlterColumnType("Orders", "Id", typeof(int), typeof(long), "int", "bigint"))).SafeAlternative!;

        Assert.Equal(online, advice.Contains("ALTER COLUMN ... WITH (ONLINE = ON)", StringComparison.Ordinal));
        Assert.Contains("Add a new column of the target type", advice);
    }

    [Theory]
    [InlineData(typeof(string), -1, null)]                 // nvarchar(max), as before
    [InlineData(typeof(string), 5000, Severity.Warning)]   // too long for nvarchar(n): max, except in an index
    [InlineData(typeof(string), 100, Severity.Error)]
    public void TypeChange_WithoutTheNewType_ReadsTheLengthAsTheProviderDoes(Type clrType, int maxLength, Severity? expected)
    {
        AlterColumnOperation change = Build.AlterColumnType("Orders", "Value", clrType, clrType, "nvarchar(max)");
        change.MaxLength = maxLength;

        Assert.Equal(expected, Analyze(RuleIds.MC0005, change).SingleOrDefault()?.Severity);
    }

    [Theory]
    [InlineData(RuleIds.MC0004)]
    [InlineData(RuleIds.MC0005)]
    public void OnlineChangeOfAColumn_SaysWhenSqlServerRefusesIt(string ruleId) =>
        Assert.Contains("error 5074 while an index, a key or a default uses the column", Advice(ruleId, efCoreMajor: 10));

    [Fact]
    public void IdentityColumn_HasNoDefault()
    {
        // dotnet ef writes defaultValue: 0, and the provider leaves it out: ADD [Number] int NOT NULL IDENTITY.
        AddColumnOperation column = Build.Annotated(
            Build.AddNotNullColumnWithDefault("Orders", "Number", constant: 0), "SqlServer:Identity", "1, 1");

        Assert.Empty(Analyze(RuleIds.MC0011, Build.SqlServer(2022, "Orders"), column));
        Assert.Single(Analyze(RuleIds.MC0014, Build.SqlServer(2022, "Orders"), column));
    }

    [Fact]
    public void PersistedColumn_IsAnError()
    {
        Diagnostic diagnostic = Assert.Single(Analyze(RuleIds.MC0013, Build.GeneratedColumn("Orders", "Total", stored: true)));

        Assert.Equal(Severity.Error, diagnostic.Severity);
        Assert.Contains("Sch-M", diagnostic.Message);
        Assert.Contains("without PERSISTED", diagnostic.SafeAlternative);
        Assert.Empty(Analyze(RuleIds.MC0013, Build.GeneratedColumn("Orders", "Total", stored: false)));
    }

    [Theory]
    [InlineData("SqlServer:Identity", "1, 1", true)]
    [InlineData("SqlServer:Identity", "1000, 5", true)]
    [InlineData("SqlServer:ValueGenerationStrategy", "IdentityColumn", true)]
    [InlineData("SqlServer:Identity", null, false)]
    [InlineData("SqlServer:ValueGenerationStrategy", "SequenceHiLo", false)]
    [InlineData("SqlServer:ValueGenerationStrategy", "None", false)]
    [InlineData("Npgsql:ValueGenerationStrategy", "IdentityByDefaultColumn", false)]
    public void IdentityColumn_IsRecognizedByBothAnnotations(string annotation, string? value, bool reported)
    {
        AddColumnOperation column = Build.Annotated(Build.AddColumn("Orders", "Number"), annotation, value);

        Assert.Equal(reported ? Severity.Error : null, Analyze(RuleIds.MC0014, column).SingleOrDefault()?.Severity);
    }

    [Fact]
    public void IdentityColumn_AdvisesASequenceAndNamesTheCostOfTheLastStep()
    {
        string advice = Assert.Single(Analyze(
            RuleIds.MC0014, Build.Annotated(Build.AddColumn("Orders", "Number"), "SqlServer:Identity", "1, 1"))).SafeAlternative!;

        Assert.Contains("DEFAULT NEXT VALUE FOR", advice);
        Assert.Contains("reads every row", advice);
    }

    [Fact]
    public void UniqueConstraint_IsAnError()
    {
        Diagnostic diagnostic = Assert.Single(Analyze(RuleIds.MC0015, Build.AddUniqueConstraint("Orders", "AK_Orders_Code")));

        Assert.Equal(Severity.Error, diagnostic.Severity);
        Assert.Contains("Sch-M", diagnostic.Message);
        Assert.Contains("UNIQUE (...) WITH (ONLINE = ON)", diagnostic.SafeAlternative);
    }

    [Theory]
    [InlineData(RuleIds.MC0003)]
    [InlineData(RuleIds.MC0004)]
    [InlineData(RuleIds.MC0005)]
    [InlineData(RuleIds.MC0015)]
    public void OnlineAdvice_NamesTheTransactionTheEditionAndTheErrorWithoutIt(string ruleId)
    {
        string advice = Advice(ruleId, efCoreMajor: 10);

        Assert.Contains("suppressTransaction: true", advice);
        Assert.Contains("alone in its migration", advice);
        Assert.Contains("Enterprise", advice);
        Assert.Contains("error 1712", advice);
        Assert.Contains("maintenance window", advice);
        Assert.DoesNotContain("EF Core 9", advice);
        Assert.Contains("EF Core 9 runs all pending migrations in one transaction", Advice(ruleId, efCoreMajor: 9));
    }

    [Theory]
    [InlineData(RuleIds.MC0006)]
    [InlineData(RuleIds.MC0012)]
    public void NoCheckAdvice_SaysThatTheSecondStepCostsTheSame(string ruleId)
    {
        string advice = Advice(ruleId, efCoreMajor: 9);

        Assert.Contains("WITH CHECK CHECK CONSTRAINT", advice);
        Assert.Contains("takes the same lock and reads every row", advice);
        Assert.Contains("maintenance window", advice);
        Assert.DoesNotContain("EF Core 9", advice);
    }

    [Fact]
    public void ColumnWithDefault_AdviceNamesTheCostOfTheLastStep()
    {
        string advice = Assert.Single(Analyze(
            RuleIds.MC0011, Build.SqlServer(2022, "Orders"), Build.AddNotNullColumnWithDefault("Orders", "State", constant: 1))).SafeAlternative!;

        Assert.Contains("Enterprise", advice);
        Assert.Contains("reads every row", advice);
    }

    [Theory]
    [InlineData("CREATE INDEX ix ON dbo.t (c) WITH (ONLINE = ON)", false)]
    [InlineData("CREATE INDEX ix ON dbo.t (c) WITH (FILLFACTOR = 80, ONLINE=ON)", false)]
    [InlineData("CREATE INDEX ix ON dbo.t (c)", true)]
    [InlineData("CREATE INDEX ix ON online (c)", true)]
    public void RawSql_HintAboutConcurrently_IsNotForAnOnlineIndex(string sql, bool hint) =>
        Assert.Equal(hint, Assert.Single(Analyze(
            RuleIds.MC0010, new AnalysisContext(DbProvider.SqlServer(2022, SqlServerEdition.Standard)), Build.Sql(sql, suppressTransaction: true)))
            .Message.Contains("CONCURRENTLY", StringComparison.Ordinal));

    private static string Advice(string ruleId, int efCoreMajor)
    {
        MigrationOperation operation = ruleId switch
        {
            RuleIds.MC0003 => Build.CreateIndex("Orders", "IX_Orders_Note"),
            RuleIds.MC0004 => Build.SetNotNull("Orders", "Note"),
            RuleIds.MC0005 => Build.AlterColumnType("Orders", "Id", typeof(int), typeof(long), "int", "bigint"),
            RuleIds.MC0006 => Build.AddForeignKey("Orders", "FK_Orders_Customers"),
            RuleIds.MC0012 => Build.AddCheckConstraint("Orders", "CK_Orders_Quantity"),
            _ => Build.AddUniqueConstraint("Orders", "AK_Orders_Code"),
        };
        return Assert.Single(Analyze(ruleId, Build.SqlServer(), Build.MigrationOnEfCore(efCoreMajor, "001_Change", operation))).SafeAlternative!;
    }

    private static IReadOnlyList<Diagnostic> ChangeType(string oldType, string newType) =>
        Analyze(RuleIds.MC0005, Build.AlterColumnType("Orders", "Value", typeof(string), typeof(string), oldType, newType));

    private static IReadOnlyList<Diagnostic> Analyze(string ruleId, MigrationOperation operation) =>
        Analyze(ruleId, Build.SqlServer(), operation);

    private static IReadOnlyList<Diagnostic> Analyze(string ruleId, AnalysisContext context, MigrationOperation operation) =>
        Analyze(ruleId, context, Build.MigrationOnEfCore(10, "001_Change", operation));

    private static IReadOnlyList<Diagnostic> Analyze(string ruleId, AnalysisContext context, MigrationInfo migration) =>
        new MigrationAnalyzer([MigrationAnalyzer.DefaultRules().Single(rule => rule.Id == ruleId)])
            .Analyze([migration], context).Diagnostics;
}
