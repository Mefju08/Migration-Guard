using Microsoft.EntityFrameworkCore.Migrations.Operations;
using MigrationGuard.Core;
using MigrationGuard.LockLab;

namespace MigrationGuard.Evidence.Tests;

/// <summary>Compares what the rules assume about transactions with what <c>Migrate()</c> did.</summary>
public sealed class TransactionTests
{
    private static readonly TransactionEvidence PostgreSql = EvidenceFiles.ReadTransactions(TransactionEngine.PostgreSql);

    private static readonly int[] Supported = [8, 9, 10, 11];

    public static TheoryData<int> EfCoreMajors => new(Supported);

    public static TheoryData<string> Engines => new(TransactionEngine.All.Select(engine => engine.Name));

    public static TheoryData<string, int> EnginesAndEfCoreMajors
    {
        get
        {
            var data = new TheoryData<string, int>();
            foreach (TransactionEngine engine in TransactionEngine.All)
            {
                foreach (int major in Supported)
                    data.Add(engine.Name, major);
            }

            return data;
        }
    }

    [Theory]
    [MemberData(nameof(Engines))]
    public void Every_supported_ef_core_is_measured(string engine) =>
        Assert.Equal(Supported, EvidenceFiles.ReadTransactions(TransactionEngine.Find(engine)).Runs.Select(MajorOf));

    /// <summary>The whole partition, on the same compiled migrations that ran.</summary>
    [Theory]
    [MemberData(nameof(EnginesAndEfCoreMajors))]
    public void The_analysis_splits_migrations_into_the_transactions_that_ran(string engineName, int efCoreMajor)
    {
        TransactionEngine engine = TransactionEngine.Find(engineName);
        TransactionRun run = Run(engine, efCoreMajor);

        Assert.All(engine.Scenarios, scenario =>
        {
            MigrationInfo[] migrations = MigrationsOf(scenario.Context, ProfileOf(engine), run);
            IReadOnlyList<CommandRun> commands = run.Commands(scenario.Id);
            Assert.Equal(commands.Select(c => c.Migration), migrations.SelectMany(m => m.UpOperations.Select(_ => m.Id)));

            Assert.Equal(TransactionsOf(commands), TransactionsOf(migrations, ProfileOf(engine)));
        });
    }

    [Theory]
    [MemberData(nameof(Engines))]
    public void A_lock_reaches_the_next_migration_only_with_ef_core_9_and_never_past_suppressTransaction(string engine) =>
        Assert.All(Supported, major =>
        {
            TransactionRun run = Run(TransactionEngine.Find(engine), major);
            Assert.Equal(major == 9, run.LockHeldByNextMigration(TransactionRun.NextMigration) is not null);
            Assert.Null(run.LockHeldByNextMigration(TransactionRun.SuppressTransaction));
        });

    [Theory]
    [MemberData(nameof(EfCoreMajors))]
    public void The_advices_mention_suppressTransaction_exactly_where_the_next_migration_is_not_enough(int efCoreMajor)
    {
        TransactionRun run = Run(TransactionEngine.PostgreSql, efCoreMajor);
        bool lockIsHeld = run.LockHeldByNextMigration(TransactionRun.NextMigration) is not null;
        ILookup<string, string> advices = AdvicesOn(run);

        Assert.Null(run.LockHeldByNextMigration(TransactionRun.SuppressTransaction));
        Assert.All([RuleIds.MC0004, RuleIds.MC0006, RuleIds.MC0012], rule =>
        {
            Assert.NotEmpty(advices[rule]);
            Assert.All(advices[rule], advice => Assert.Equal(lockIsHeld, advice.Contains("suppressTransaction: true", StringComparison.Ordinal)));
        });
    }

    [Theory]
    [MemberData(nameof(EfCoreMajors))]
    public void Validation_takes_no_stronger_lock_than_the_advices_say(int efCoreMajor)
    {
        // Outside of a transaction nothing is left to see when the statement is done.
        TransactionRun run = Run(TransactionEngine.PostgreSql, efCoreMajor);
        string scenario = run.SharesTransactions ? TransactionRun.SuppressTransaction : TransactionRun.NextMigration;
        string? expected = run.SharesTransactions ? null : "SHARE UPDATE EXCLUSIVE";

        Assert.All(
            run.Commands(scenario).Where(c => c.Sql.Contains("VALIDATE", StringComparison.Ordinal)),
            command => Assert.Equal(expected, command.HeldAfter));
    }

    [Fact]
    public void A_changed_result_is_a_difference_but_a_patch_release_of_the_server_is_not()
    {
        TransactionRun first = PostgreSql.Runs[0];

        Assert.True(PostgreSql.SaysTheSameAs(PostgreSql with { ServerVersion = "17.99" }));
        Assert.False(PostgreSql.SaysTheSameAs(PostgreSql with { Runs = [first with { EfCore = "8.0.99" }, .. PostgreSql.Runs.Skip(1)] }));
    }

    private static TransactionRun Run(TransactionEngine engine, int efCoreMajor) =>
        EvidenceFiles.ReadTransactions(engine).Runs.Single(run => MajorOf(run) == efCoreMajor);

    private static ProviderProfile ProfileOf(TransactionEngine engine) =>
        engine == TransactionEngine.PostgreSql ? DbProvider.PostgreSql(17) : DbProvider.SqlServer(2025);

    private static int MajorOf(TransactionRun run) => Version.Parse(run.EfCore).Major;

    /// <summary>The migrations as if they had been compiled against the versions of the run.</summary>
    private static MigrationInfo[] MigrationsOf(Type context, ProviderProfile profile, TransactionRun run) =>
    [
        .. MigrationLoader.Load(context.Assembly, context, profile.ActiveProvider).Select(m => new MigrationInfo(
            m.Id, m.UpOperations, [], providerPackageVersion: Version.Parse(run.ProviderVersion), efCoreVersion: Version.Parse(run.EfCore))),
    ];

    /// <summary>For every command, the positions of the commands in the same transaction.</summary>
    private static string[] TransactionsOf(IReadOnlyList<CommandRun> commands) =>
    [
        .. commands.Select((command, position) => command.Transaction is null
            ? $"{position}"
            : string.Join(' ', Enumerable.Range(0, commands.Count).Where(i => commands[i].Transaction == command.Transaction))),
    ];

    private static string[] TransactionsOf(MigrationInfo[] migrations, ProviderProfile profile)
    {
        var recorder = new Recorder();
        new MigrationAnalyzer([recorder]).Analyze(
            migrations, new AnalysisContext(profile), new AnalysisOptions { DeployedTogether = true });
        MigrationOperation[] all = [.. migrations.SelectMany(m => m.UpOperations)];
        return [.. recorder.Transactions.Select(transaction => string.Join(' ', transaction.Select(o => Array.IndexOf(all, o.Operation))))];
    }

    private static ILookup<string, string> AdvicesOn(TransactionRun run)
    {
        MigrationInfo[] migrations =
        [
            .. LabEngine.PostgreSql.Cases.Where(c => c.Role == CaseRole.Operation).Select(c => new MigrationInfo(
                c.Id, c.Migrations[0].Operations(null), [], efCoreVersion: Version.Parse(run.EfCore))),
        ];
        return MigrationAnalyzer.CreateDefault().Analyze(migrations, new AnalysisContext(DbProvider.PostgreSql(17)))
            .Diagnostics.ToLookup(d => d.RuleId, d => d.SafeAlternative ?? "");
    }

    private sealed class Recorder : IMigrationRule
    {
        public string Id => "TEST";

        public List<IReadOnlyList<TransactionOperation>> Transactions { get; } = [];

        public IEnumerable<Diagnostic> Analyze(MigrationInfo migration, AnalysisContext ctx)
        {
            Transactions.AddRange(migration.UpOperations.Select(op => ctx.TransactionOf(migration, op)));
            return [];
        }
    }
}
