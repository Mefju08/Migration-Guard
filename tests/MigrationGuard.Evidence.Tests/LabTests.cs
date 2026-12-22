using System.Data.Common;
using MigrationGuard.LockLab;

namespace MigrationGuard.Evidence.Tests;

/// <summary>What the lab records, with a made-up database.</summary>
public sealed class LabTests
{
    private static readonly LabCase ThreeSteps = new("mc0004-x", "x", CaseRole.Operation);

    [Fact]
    public async Task A_rejected_statement_is_a_result_and_ends_the_case()
    {
        CaseResult result = Assert.Single(await Measure(sql =>
            sql == "first" ? throw new StepRejectedException("1075: no") : new StepResult { Sql = [] }));

        Assert.Equal("1075: no", Assert.Single(result.Steps).Error);
    }

    [Fact]
    public async Task A_failure_of_the_lab_is_not_a_result() =>
        await Assert.ThrowsAsync<TimeoutException>(() => Measure(_ => throw new TimeoutException()));

    [Fact]
    public async Task What_ran_without_being_measured_is_recorded_with_the_next_step()
    {
        CaseResult result = Assert.Single(await Measure(sql => new StepResult { Sql = [new LabStatement(sql)] }));

        Assert.Equal(["first", "last"], result.Steps.Select(s => s.Sql.Single().Text));
        Assert.Null(result.Steps[0].Preparation);
        Assert.Equal(["backfill"], result.Steps[1].Preparation!.Select(s => s.Text));
    }

    /// <summary>The lab reads single rows itself, and the server may count them in one sample and not in the other.</summary>
    [Theory]
    [InlineData(-2, false)]
    [InlineData(2, false)]
    [InlineData(39_000, true)]
    public void A_few_more_rows_read_on_PostgreSql_are_no_growth(long additionalRowsRead, bool grows) =>
        Assert.Equal(grows, PostgreSqlLab.Grows("x", additionalRowsRead));

    [Fact]
    public void A_part_of_the_table_read_on_PostgreSql_is_no_result() =>
        Assert.Throws<InvalidOperationException>(() => PostgreSqlLab.Grows("x", 5_000));

    [Theory]
    [InlineData(100, 0, false)]
    [InlineData(10, 10, false)]
    [InlineData(2, 18, true)]
    [InlineData(0, 100, true)]
    public void Many_attempts_with_a_clear_majority_say_whether_an_operation_on_SqlServer_blocks(int succeeded, int failed, bool blocked) =>
        Assert.Equal(blocked, new Attempts(succeeded, failed).Blocked);

    [Theory]
    [InlineData(19, 0)]
    [InlineData(0, 19)]
    [InlineData(9, 11)]
    [InlineData(3, 17)]
    public void Few_attempts_or_no_clear_majority_are_no_answer(int succeeded, int failed) =>
        Assert.Null(new Attempts(succeeded, failed).Blocked);

    [Theory]
    [InlineData(9 * 39_000, false)]
    [InlineData(41 * 39_000, true)]
    public void A_log_record_for_every_row_on_SqlServer_is_a_rewrite(long additionalLogBytes, bool rewrites) =>
        Assert.Equal(rewrites, SqlServerLab.Rewrites("x", Sample(logBytes: 500), Sample(logBytes: 500 + additionalLogBytes)));

    [Fact]
    public void New_storage_on_SqlServer_is_a_rewrite_even_without_a_record_for_every_row() =>
        Assert.True(SqlServerLab.Rewrites("x", Sample(newStorage: true), Sample(newStorage: true)));

    [Fact]
    public void A_little_log_for_every_row_or_a_rewrite_of_one_size_only_is_no_result()
    {
        Assert.Throws<InvalidOperationException>(() => SqlServerLab.Rewrites("x", Sample(), Sample(logBytes: 20 * 39_000)));
        Assert.Throws<InvalidOperationException>(() => SqlServerLab.Rewrites("x", Sample(), Sample(newStorage: true)));
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(71, true)]
    [InlineData(493, true)]
    public void Reading_as_much_as_the_smallest_index_on_SqlServer_is_reading_every_row(long pagesRead, bool everyRow) =>
        Assert.Equal(everyRow, SqlServerLab.ReadsEveryRow("x", pagesRead, smallestIndex: 71));

    [Fact]
    public void A_part_of_the_smallest_index_on_SqlServer_is_no_result() =>
        Assert.Throws<InvalidOperationException>(() => SqlServerLab.ReadsEveryRow("x", 70, smallestIndex: 71));

    [Theory]
    [InlineData(1712, 16, true)]
    [InlineData(1205, 13, false)]
    [InlineData(1222, 16, false)]
    [InlineData(-2, 11, false)]
    [InlineData(1105, 17, false)]
    public void Only_an_error_about_the_operation_itself_is_a_result_on_SqlServer(int number, byte errorClass, bool rejection) =>
        Assert.Equal(rejection, SqlServerLab.IsRejection(number, errorClass));

    /// <summary>Otherwise the lock it ends with would pass for the one others meet all the time.</summary>
    [Fact]
    public void Every_online_operation_of_a_case_is_watched_while_it_runs()
    {
        string[] online =
        [
            .. EvidenceFiles.ReadAll()
                .Where(evidence => evidence.Engine == LabEngine.SqlServer.Name)
                .SelectMany(evidence => evidence.Cases).SelectMany(result => result.Steps).SelectMany(step => step.Sql)
                .Select(statement => statement.Text)
                .Where(text => text.Contains("ONLINE = ON", StringComparison.Ordinal) && !text.Contains("ON [order_notes]", StringComparison.Ordinal)) // a new table
                .Distinct(),
        ];

        Assert.NotEmpty(online);
        Assert.All(online, text => Assert.Matches(SqlServerLab.LetsOthersInMeanwhile(), text));
    }

    [Fact]
    public void The_strongest_lock_on_SqlServer_is_the_one_that_blocks_most()
    {
        Assert.Equal("Sch-M", SqlServerLocks.Strongest(["Sch-S", "Sch-M", "S"]));
        Assert.Equal("S", SqlServerLocks.Strongest(["Sch-S", "S", "IS"]));
        Assert.Null(SqlServerLocks.Strongest([]));
    }

    private static StatementSample Sample(long logBytes = 0, bool newStorage = false) => new(PagesRead: 0, logBytes, newStorage, Locks: []);

    private static async Task<IReadOnlyList<CaseResult>> Measure(Func<string, StepResult> measure)
    {
        await using var lab = new FakeLab(measure);
        return await lab.MeasureAsync(ThreeSteps, [[Step("first")], [Step("backfill", measured: false)], [Step("last")]]);
    }

    private static SqlStep Step(string sql, bool measured = true) => new([new LabStatement(sql)], measured);

    private sealed class FakeLab(Func<string, StepResult> measure) : Lab
    {
        public override string ServerVersion => "1";

        public override ValueTask DisposeAsync() => ValueTask.CompletedTask;

        protected override Task<StepResult> MeasureAsync(StepRun run) => Task.FromResult(measure(run.Step.Statements[0].Text));

        protected override string? RejectionOf(DbException error) => null;
    }
}
