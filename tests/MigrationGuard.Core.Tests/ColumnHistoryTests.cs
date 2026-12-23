using Microsoft.EntityFrameworkCore.Migrations.Operations;
using MigrationGuard.Core.Release;
using MigrationGuard.Core.Tests.Support;

namespace MigrationGuard.Core.Tests;

/// <summary>What the operations before a change, and the model after it, say about a column. A migration scaffolded on
/// another branch can repeat a change that is already in the database.</summary>
public class ColumnHistoryTests
{
    private static readonly MigrationInfo MakesEmailRequired = Build.Migration("001_Required", [NotNull("Users", "Email", "")]);

    // MC0004 ---------------------------------------------------------------

    public static TheoryData<string> Engines => ["postgresql", "sqlserver", "mysql"];

    [Theory]
    [MemberData(nameof(Engines))]
    public void NotNull_ColumnIsAlreadyNotNull_IsReportedOnce(string engine) =>
        Assert.Equal(["001_Required"], NotNullFindings(engine, MakesEmailRequired, Repeats()));

    [Theory]
    [MemberData(nameof(Engines))]
    public void NotNull_ColumnWasCreatedNotNull_IsSilent(string engine) =>
        Assert.Empty(NotNullFindings(
            engine,
            Build.Migration("001_Create", [Build.CreateTable("Users", Column("Users", "Email", isNullable: false))]),
            Repeats()));

    // Measured on PostgreSQL 15 to 19: the provider updates the rows without a value first, after it took the lock. Only
    // version 17 and later know that there are none.
    [Theory]
    [InlineData(16, 2)]
    [InlineData(17, 1)]
    public void NotNull_RepeatedWithADefault_StillScansBeforePostgreSql17(int version, int findings) =>
        Assert.Equal(findings, Findings(
            RuleIds.MC0004, Build.PostgreSql(version), MakesEmailRequired, Build.Migration("002_Again", [NotNull("Users", "Email", "")])).Count);

    public static TheoryData<string, MigrationOperation> ChangesThatMakeTheColumnUnknown => new()
    {
        { "nullable again", Nullable("Users", "Email") },
        { "dropped and added", Build.AddColumn("Users", "Email") },
        { "another table with the name", Build.RenameTable("Guests", "Users") },
        { "another column with the name", Build.RenameColumn("Users", "Mail", "Email") },
        { "raw SQL that changes the schema", Build.Sql("/* undo */ ALTER TABLE \"Users\" ALTER COLUMN \"Email\" DROP NOT NULL") },
        { "raw SQL that can run anything", Build.Sql("EXEC RelaxColumns") },
        { "an operation of the project", new RelaxColumnsOperation() },
        { "its own kind of a known operation", new AddAuditedColumnOperation { Table = "Users", Name = "Age", ClrType = typeof(int) } },
        { "the same table with its schema", InSchema("dbo", Nullable("Users", "Email")) },
        { "the same table dropped with its schema", new DropTableOperation { Schema = "dbo", Name = "Users" } },
        { "another table with the name and a schema", new RenameTableOperation { Schema = "dbo", Name = "Guests", NewName = "Users" } },
        // SQL Server and MySQL usually do not tell these apart.
        { "the table in another case", Nullable("users", "Email") },
        { "the column in another case", Nullable("Users", "email") },
        { "the column dropped in another case", Build.DropColumn("Users", "EMAIL") },
    };

    [Theory]
    [MemberData(nameof(ChangesThatMakeTheColumnUnknown))]
    public void NotNull_ColumnChangedInBetween_IsReported(string change, MigrationOperation operation)
    {
        MigrationInfo between = Build.Migration("002_Between", [operation]);

        Assert.True(
            NotNullFindings("postgresql", MakesEmailRequired, between, Repeats("003_Again")).Contains("003_Again"), change);
    }

    [Fact]
    public void NotNull_ChangedInBetweenWithoutTheSchema_IsReported()
    {
        MigrationInfo[] migrations =
        [
            Build.Migration("001_Required", [InSchema("dbo", NotNull("Users", "Email"))]),
            Build.Migration("002_Optional", [Nullable("Users", "Email")]),
            Build.Migration("003_Again", [InSchema("dbo", NotNull("Users", "Email"))]),
        ];

        Assert.Equal(["001_Required", "003_Again"], NotNullFindings("sqlserver", migrations));
    }

    [Fact]
    public void NotNull_TableOfTheSameNameInAnotherSchemaChangedInBetween_IsSilent()
    {
        MigrationInfo[] migrations =
        [
            Build.Migration("001_Required", [InSchema("sales", NotNull("Users", "Email"))]),
            Build.Migration("002_Optional", [InSchema("audit", Nullable("Users", "Email"))]),
            Build.Migration("003_Again", [InSchema("sales", NotNull("Users", "Email"))]),
        ];

        Assert.Equal(["001_Required"], NotNullFindings("sqlserver", migrations));
    }

    [Fact]
    public void NotNull_TableMovedToASchemaInBetween_IsSilent() =>
        Assert.Equal(["001_Required"], NotNullFindings(
            "sqlserver",
            MakesEmailRequired,
            Build.Migration("002_Move", [new RenameTableOperation { Name = "Users", NewName = "Users", NewSchema = "app" }]),
            Build.Migration("003_Again", [InSchema("app", NotNull("Users", "Email"))])));

    [Fact]
    public void NotNull_MigrationInBetweenIsNotRead_IsReported() =>
        Assert.Contains("003_Again", NotNullFindings(
            "postgresql", MakesEmailRequired, Build.Migration("002_InTheBaseline", []), Repeats("003_Again")));

    [Fact]
    public void NotNull_ColumnAndTableRenamedInBetween_IsSilent() =>
        Assert.Equal(["001_Required"], NotNullFindings(
            "postgresql",
            MakesEmailRequired,
            Build.Migration("002_Rename", [Build.RenameColumn("Users", "Email", "Mail"), Build.RenameTable("Users", "People")]),
            Build.Migration("003_Again", [NotNull("People", "Mail")])));

    [Theory]
    [InlineData("UPDATE \"Users\" SET \"Email\" = 'x', \"CreatedBy\" = 'migration'")]
    [InlineData("INSERT INTO \"Users\" (\"Email\") VALUES ('x')")]
    public void NotNull_OnlyDataChangesInBetween_IsSilent(string sql) =>
        Assert.Equal(["001_Required"], NotNullFindings(
            "postgresql",
            MakesEmailRequired,
            Build.Migration("002_Data", [Build.Sql(sql)]),
            Repeats("003_Again")));

    [Fact]
    public void NotNull_InTheBaseline_StillCountsAsHistory()
    {
        AnalysisResult result = MigrationAnalyzer.CreateDefault().Analyze(
            [MakesEmailRequired, Repeats()], Build.PostgreSql(), new AnalysisOptions { Baseline = new HashSet<string> { "001_Required" } });

        Assert.DoesNotContain(result.Diagnostics, d => d.RuleId == RuleIds.MC0004);
    }

    /// <summary>No database takes such a table, but a skipped migration never fails the run (ADR-002).</summary>
    [Fact]
    public void NotNull_BaselinedMigrationNamesAColumnTwice_StillCountsAsHistory()
    {
        MigrationInfo broken = Build.Migration("001_Broken", [Build.CreateTable(
            "Users", Column("Users", "Email", isNullable: true), Column("Users", "Email", isNullable: false))]);

        AnalysisResult result = MigrationAnalyzer.CreateDefault().Analyze(
            [broken, Repeats()], Build.PostgreSql(), new AnalysisOptions { Baseline = new HashSet<string> { broken.Id } });

        Assert.Equal((1, 1), (result.AnalyzedMigrationCount, result.BaselinedMigrationCount));
    }

    /// <summary>
    /// Migrations that are deployed together share a transaction on EF Core 9, so three rules can say something else than in
    /// a run over the whole history. No other rule may, and none at all when every migration is a deployment of its own.
    /// </summary>
    [Theory]
    [InlineData(false, "")]
    [InlineData(true, "MC0003,MC0007,MC0010")]
    public void EarlierMigrationsAreInTheBaseline_OnlyRulesAboutTheTransactionFindSomethingElse(bool deployedTogether, string expected)
    {
        MigrationInfo[] history =
        [
            OnEfCore9("001_Create", Build.CreateTable("Users", Column("Users", "Email", isNullable: true))),
            OnEfCore9("002_Add", Build.AddColumn("Users", "Nick")),
            OnEfCore9("003_Index", Build.Annotated(Build.CreateIndex("Users", "ix_nick", "Nick"), "SqlServer:Online", true)),
            OnEfCore9("004_Update", Build.UpdateData("Users")),
            OnEfCore9("005_RawIndex", Build.Sql("CREATE INDEX ix_email ON Users (Email) WITH (ONLINE = ON)")),
            OnEfCore9("006_Required", NotNull("Users", "Email")),
            OnEfCore9("007_Again", NotNull("Users", "Email")),
            OnEfCore9("008_Type", Build.AlterColumnType("Users", "Nick", typeof(string), typeof(int))),
            OnEfCore9("009_Key", Build.AddForeignKey("Users", "fk_users")),
            OnEfCore9("010_Rename", Build.RenameColumn("Users", "Nick", "Name")),
            OnEfCore9("011_Drop", Build.DropColumn("Users", "Name")),
        ];
        Diagnostic[] full = [.. Analyze([], false)];
        var different = new SortedSet<string>(StringComparer.Ordinal);
        for (int skipped = 1; skipped < history.Length; skipped++)
        {
            HashSet<string> baseline = [.. history.Take(skipped).Select(migration => migration.Id)];
            Diagnostic[] rest = [.. full.Where(d => !baseline.Contains(d.MigrationId))];
            Diagnostic[] actual = [.. Analyze(baseline, deployedTogether)];
            different.UnionWith(rest.Except(actual).Concat(actual.Except(rest)).Select(d => d.RuleId));
        }

        Assert.Equal(expected, string.Join(',', different));
        Assert.Superset(
            new HashSet<string> { "MC0001", "MC0002", "MC0004", "MC0005", "MC0006", "MC0007" },
            full.Select(d => d.RuleId).ToHashSet());

        IReadOnlyList<Diagnostic> Analyze(HashSet<string> baseline, bool together) => MigrationAnalyzer.CreateDefault()
            .Analyze(history, Enterprise, new AnalysisOptions { Baseline = baseline, DeployedTogether = together }).Diagnostics;

        static MigrationInfo OnEfCore9(string id, MigrationOperation operation) => Build.MigrationOnEfCore(9, id, operation);
    }

    // The database has every baselined migration already, also one that a later timestamp puts after the judged one.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void NotNull_BaselinedMigrationHasALaterId_IsBeforeTheJudgedOne(bool isRequiredThere)
    {
        MigrationInfo deployed = Build.Migration(
            "003_Deployed", [isRequiredThere ? NotNull("Users", "Email") : Nullable("Users", "Email")]);
        MigrationInfo first = isRequiredThere ? Build.Migration("001_Create", [Build.AddColumn("Users", "Email")]) : MakesEmailRequired;

        AnalysisResult result = MigrationAnalyzer.CreateDefault().Analyze(
            [first, Repeats(), deployed],
            Build.PostgreSql(),
            new AnalysisOptions { Baseline = new HashSet<string> { first.Id, deployed.Id } });

        Assert.Equal(isRequiredThere ? 0 : 1, result.Diagnostics.Count(d => d.RuleId == RuleIds.MC0004));
    }

    /// <summary>The release tells what the database has. What is baselined but not released still runs in its order.</summary>
    [Theory]
    [InlineData(true, 0)]
    [InlineData(false, 1)]
    public void NotNull_MigrationWithALaterId_IsBeforeTheJudgedOneOnlyWhenTheReleaseHasIt(bool isReleased, int findings)
    {
        MigrationInfo first = Build.Migration("001_Create", [Build.AddColumn("Users", "Email")]);
        MigrationInfo later = Build.Migration("003_Later", [NotNull("Users", "Email")]);
        var release = new ReleaseContext(
            "v1", "abc1234", new HashSet<string>(isReleased ? [first.Id, later.Id] : [first.Id]), [], new Dictionary<MigrationOperation, ReleaseUse>());

        AnalysisResult result = MigrationAnalyzer.CreateDefault().Analyze(
            [first, Repeats(), later],
            Build.PostgreSql().With(release, leftBehind: null),
            new AnalysisOptions { Baseline = new HashSet<string> { later.Id } });

        Assert.Equal(findings, result.Diagnostics.Count(d => d.RuleId == RuleIds.MC0004));
        Assert.Equal((1, 2), (result.AnalyzedMigrationCount, result.BaselinedMigrationCount));
    }

    [Fact]
    public void NotNull_TypeChangesInTheSameStatementOnMySql_SaysThatWritesWait()
    {
        AlterColumnOperation alter = NotNull("Users", "Email");
        (alter.ColumnType, alter.OldColumn.ColumnType) = ("varchar(100)", "longtext");

        Diagnostic diagnostic = Assert.Single(Findings(RuleIds.MC0004, Build.MySql(), Build.Migration("001_Limit", [alter])));

        Assert.Contains("copies the table", diagnostic.Message);
        Assert.Contains("writes wait", diagnostic.Message);
        Assert.DoesNotContain("in place", diagnostic.Message);
    }

    [Fact]
    public void NotNull_TypeMayChangeInTheSameStatementOnMySql_ClaimsNeither()
    {
        AlterColumnOperation alter = NotNull("Users", "Email");
        alter.ColumnType = "longtext";

        Diagnostic diagnostic = Assert.Single(Findings(RuleIds.MC0004, Build.MySql(), Build.Migration("001_Unnamed", [alter])));

        Assert.Contains("unless the type of the column changes, too", diagnostic.Message);
    }

    // MC0005 ---------------------------------------------------------------

    [Fact]
    public void TypeChange_ColumnAddedInTheSameMigrationWithTheNewType_IsSilent()
    {
        AlterColumnOperation alter = NotNull("Users", "Bio");
        alter.ColumnType = "nvarchar(max)";
        // Written by hand: the scaffolder names the old type, and a missing one leaves the CLR type at int.
        alter.OldColumn = new AddColumnOperation();
        AddColumnOperation add = Column("Users", "Bio", isNullable: true);
        add.ColumnType = "nvarchar(max)";

        Assert.Empty(Findings(
            RuleIds.MC0005, Build.SqlServer(), Build.Migration("001_Bio", [add, Build.Sql("UPDATE Users SET Bio = ''"), alter])));
    }

    [Fact]
    public void TypeChange_ColumnAddedInTheSameMigrationWithAnotherType_ReportsTheRealChange()
    {
        AlterColumnOperation alter = NotNull("Users", "Bio");
        alter.ColumnType = "nvarchar(100)";
        alter.OldColumn = new AddColumnOperation { ClrType = typeof(string) };
        AddColumnOperation add = Column("Users", "Bio", isNullable: true);
        add.ColumnType = "nvarchar(max)";

        Diagnostic diagnostic = Assert.Single(Findings(RuleIds.MC0005, Build.SqlServer(), Build.Migration("001_Bio", [add, alter])));

        Assert.Equal(Severity.Error, diagnostic.Severity);
    }

    [Theory]
    [InlineData("nvarchar(450)", null)]
    [InlineData("nvarchar(max)", Severity.Error)]
    public void TypeChange_NewTypeIsOnlyInTheModel_IsComparedWithIt(string typeInTheModel, Severity? expected)
    {
        AlterColumnOperation alter = NotNull("Users", "Email");
        alter.OldColumn.ColumnType = "nvarchar(450)";
        MigrationInfo migration = WithModel("001_Email", [alter], new ModelTable(
            null, "Users", ["User"], [new ModelColumn("Email", ["Email"], true, typeInTheModel)]));

        Assert.Equal(expected, Findings(RuleIds.MC0005, Build.SqlServer(), migration).SingleOrDefault()?.Severity);
    }

    // EF Core looks up a type that an operation does not name in the model of the migration, by the name of the column.
    // It does so for every operation, also when a later one changes the column again.
    [Fact]
    public void TypeChange_ColumnIsAddedAndAlteredWithoutAType_BothHaveTheOneOfTheModel()
    {
        AlterColumnOperation alter = NotNull("Users", "Kind");
        alter.OldColumn.ColumnType = "nvarchar(450)";
        MigrationInfo migration = WithModel(
            "001_Kind",
            [Column("Users", "Kind", isNullable: true), Build.Sql("UPDATE Users SET Kind = 'x'"), alter],
            new ModelTable(null, "Users", ["User"], [new ModelColumn("Kind", ["Kind"], true, "nvarchar(450)")]));

        Assert.Empty(Findings(RuleIds.MC0005, Build.SqlServer(), migration));
    }

    [Fact]
    public void TypeChange_ColumnIsRenamedLater_ModelDoesNotKnowTheName_SaysThatTheTypeIsUnknown()
    {
        AlterColumnOperation alter = NotNull("Users", "Email");
        alter.OldColumn.ColumnType = "nvarchar(450)";
        MigrationInfo migration = WithModel("001_Email", [alter, Build.RenameColumn("Users", "Email", "Mail")], new ModelTable(
            null, "Users", ["User"], [new ModelColumn("Mail", ["Mail"], true, "nvarchar(450)")]));

        Diagnostic diagnostic = Assert.Single(Findings(RuleIds.MC0005, Build.SqlServer(), migration));

        Assert.Equal(Severity.Warning, diagnostic.Severity);
        Assert.Contains("does not name the column type", diagnostic.Message);
    }

    // The models of EF Core 2 name only the types that the project chose.
    [Theory]
    [InlineData("nvarchar(max)", null)]
    [InlineData("nvarchar(100)", Severity.Error)]
    public void TypeChange_EarlierMigrationNamesNoType_ComparesWithTheOldTypeOfTheChange(string newType, Severity? expected)
    {
        AlterColumnOperation alter = NotNull("Users", "Bio");
        (alter.ColumnType, alter.OldColumn.ColumnType) = (newType, "nvarchar(max)");

        Assert.Equal(expected, Findings(
            RuleIds.MC0005,
            Build.SqlServer(),
            Build.Migration("001_Create", [Build.CreateTable("Users", Column("Users", "Bio", isNullable: true))]),
            Build.Migration("002_Bio", [alter])).SingleOrDefault()?.Severity);
    }

    // Then EF Core does not take the type of the model: without a length the new type is nvarchar(max).
    [Fact]
    public void TypeChange_OperationLeavesOutTheLengthOfTheModel_DoesNotTakeTheTypeOfTheModel()
    {
        AlterColumnOperation alter = NotNull("Users", "Email");
        alter.OldColumn.ColumnType = "nvarchar(100)";
        MigrationInfo migration = WithModel("001_Email", [alter], new ModelTable(
            null, "Users", ["User"], [new ModelColumn("Email", ["Email"], true, "nvarchar(100)") { Facets = new(MaxLength: 100) }]));

        Assert.NotEmpty(Findings(RuleIds.MC0005, Build.SqlServer(), migration));
    }

    [Fact]
    public void TypeChange_ModelCannotBeRead_SaysThatTheTypeIsUnknown()
    {
        AlterColumnOperation alter = NotNull("Users", "Email");
        alter.OldColumn.ColumnType = "nvarchar(450)";
        var migration = new MigrationInfo("001_Email", [alter], [])
        {
            ReadTargetModel = () => throw new InvalidOperationException("the model has no column for the property User.Email"),
        };

        Assert.Equal(Severity.Warning, Assert.Single(Findings(RuleIds.MC0005, Build.SqlServer(), migration)).Severity);
    }

    // MC0011 ---------------------------------------------------------------

    [Theory]
    [InlineData(typeof(bool), null, null)]
    [InlineData(typeof(int), null, null)]
    [InlineData(typeof(Guid), null, null)]
    [InlineData(typeof(string), 255, null)]
    [InlineData(typeof(string), null, Severity.Warning)] // nvarchar(max), or shorter in an index
    [InlineData(typeof(string), 5000, Severity.Warning)]
    [InlineData(typeof(object), null, Severity.Warning)]
    public void NewColumn_TypeIsNotNamed_IsTheDefaultOfTheProviderOnEnterprise(Type clrType, int? length, Severity? expected)
    {
        AddColumnOperation add = Column("Users", "Extra", isNullable: false);
        (add.ClrType, add.MaxLength, add.DefaultValue) = (clrType, length, 0);

        Assert.Equal(expected, Findings(RuleIds.MC0011, Enterprise, Build.Migration("001_Extra", [add])).SingleOrDefault()?.Severity);
    }

    [Theory]
    [InlineData("nvarchar(450)", null)]
    [InlineData("nvarchar(max)", Severity.Warning)]
    public void NewColumn_TypeIsOnlyInTheModel_IsTheOneOfTheModelOnEnterprise(string typeInTheModel, Severity? expected)
    {
        AddColumnOperation add = Column("Users", "Extra", isNullable: false);
        add.DefaultValue = "";
        MigrationInfo migration = WithModel("001_Extra", [add], new ModelTable(
            "dbo", "Users", ["User"], [new ModelColumn("Extra", ["Extra"], true, typeInTheModel)]));

        Assert.Equal(expected, Findings(RuleIds.MC0011, Enterprise, migration).SingleOrDefault()?.Severity);
    }

    private static AnalysisContext Enterprise =>
        new(DbProvider.SqlServer(2022, SqlServerEdition.Enterprise), ["Users"]);

    /// <summary>Only the SQL generator of the project knows what it runs.</summary>
    private sealed class RelaxColumnsOperation : MigrationOperation;

    private sealed class AddAuditedColumnOperation : AddColumnOperation;

    private static AlterColumnOperation InSchema(string schema, AlterColumnOperation alter)
    {
        alter.Schema = schema;
        return alter;
    }

    private static MigrationInfo Repeats(string id = "002_Again") => Build.Migration(id, [NotNull("Users", "Email")]);

    private static MigrationInfo WithModel(string id, MigrationOperation[] up, ModelTable table) =>
        new(id, up, []) { ReadTargetModel = () => [table] };

    private static AddColumnOperation Column(string table, string name, bool isNullable) =>
        new() { Table = table, Name = name, ClrType = typeof(string), IsNullable = isNullable };

    private static AlterColumnOperation NotNull(string table, string name, string? defaultValue = null)
    {
        AlterColumnOperation alter = Build.SetNotNull(table, name);
        alter.DefaultValue = defaultValue;
        return alter;
    }

    private static AlterColumnOperation Nullable(string table, string name) => new()
    {
        Table = table,
        Name = name,
        ClrType = typeof(string),
        IsNullable = true,
        OldColumn = Column(table, name, isNullable: false),
    };

    private static IEnumerable<string> NotNullFindings(string engine, params MigrationInfo[] migrations) =>
        Findings(
            RuleIds.MC0004,
            engine switch
            {
                "postgresql" => Build.PostgreSql(),
                "sqlserver" => Build.SqlServer(),
                _ => Build.MySql(),
            },
            migrations).Select(d => d.MigrationId);

    private static IReadOnlyList<Diagnostic> Findings(string ruleId, AnalysisContext context, params MigrationInfo[] migrations) =>
        [.. MigrationAnalyzer.CreateDefault().Analyze(migrations, context).Diagnostics.Where(d => d.RuleId == ruleId)];
}
