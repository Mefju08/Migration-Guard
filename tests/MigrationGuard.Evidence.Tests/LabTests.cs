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
