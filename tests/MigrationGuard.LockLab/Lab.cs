using System.Data.Common;

namespace MigrationGuard.LockLab;

/// <summary>Measures the cases of one engine on a running server.</summary>
public abstract class Lab : IAsyncDisposable
{
    protected const int SmallTable = 1_000;
    protected const int LargeTable = 40_000;

    public abstract string ServerVersion { get; }

    public abstract ValueTask DisposeAsync();

    /// <summary>Measures every step of the case, each on fresh tables with the earlier steps committed.</summary>
    public async Task<IReadOnlyList<CaseResult>> MeasureAsync(LabCase labCase, IReadOnlyList<IReadOnlyList<SqlStep>> migrations)
    {
        SqlStep[] steps = [.. migrations.SelectMany(m => m)];
        var results = new List<CaseResult>();
        foreach (LabVariant? variant in labCase.Variants.DefaultIfEmpty())
        {
            var measured = new List<StepResult>();
            for (int i = 0; i < steps.Length; i++)
            {
                if (!steps[i].Measured)
                    continue;

                measured.Add(await MeasureStepAsync(new StepRun(labCase, variant, steps[..i], steps[i])));
                if (measured[^1].Error is not null)
                    break; // the migration stops here
            }

            results.Add(new CaseResult(labCase.Id, variant?.Name, measured));
        }

        return results;
    }

    protected abstract Task<StepResult> MeasureAsync(StepRun run);

    private async Task<StepResult> MeasureStepAsync(StepRun run)
    {
        StepResult result;
        try
        {
            result = await MeasureAsync(run);
        }
        catch (StepRejectedException rejected)
        {
            result = new StepResult { Sql = run.Step.Statements, Error = rejected.Message };
        }

        LabStatement[] preparation = [.. run.Before.Reverse().TakeWhile(step => !step.Measured).Reverse().SelectMany(step => step.Statements)];
        return result with { Preparation = preparation.Length == 0 ? null : preparation };
    }

    /// <summary>Runs a statement of the migration that is being measured. Only its rejection by the server is a
    /// result; every other failure, e.g. while the tables are prepared, stops the lab.</summary>
    protected async Task ExecuteStepAsync(DbConnection connection, string sql)
    {
        try
        {
            await ExecuteAsync(connection, sql);
        }
        catch (DbException error) when (RejectionOf(error) is { } reason)
        {
            throw new StepRejectedException(reason);
        }
    }

    /// <summary>The server's error code and message, or null when the error did not come from the server.</summary>
    protected abstract string? RejectionOf(DbException error);

    protected static async Task ExecuteAsync(DbConnection connection, string sql)
    {
        await using DbCommand command = CommandFor(connection, sql);
        await command.ExecuteNonQueryAsync();
    }

    protected static async Task<T> ScalarAsync<T>(DbConnection connection, string sql)
    {
        await using DbCommand command = CommandFor(connection, sql);
        object? value = await command.ExecuteScalarAsync();
        return value is null or DBNull ? default! : (T)value;
    }

    protected static async Task<List<string>> ColumnAsync(DbConnection connection, string sql)
    {
        await using DbCommand command = CommandFor(connection, sql);
        await using DbDataReader reader = await command.ExecuteReaderAsync();
        var values = new List<string>();
        while (await reader.ReadAsync())
            values.Add(reader.GetString(0));
        return values;
    }

    private static DbCommand CommandFor(DbConnection connection, string sql)
    {
        DbCommand command = connection.CreateCommand();
        command.CommandText = sql;
        command.CommandTimeout = 120;
        return command;
    }

    /// <summary>Polls until <paramref name="condition"/> holds. A lab that waits in vain has measured nothing,
    /// so this fails loudly instead of returning a result.</summary>
    protected static async Task WaitUntilAsync(string what, Func<Task<bool>> condition)
    {
        for (int i = 0; i < 600; i++)
        {
            if (await condition())
                return;
            await Task.Delay(50);
        }

        throw new TimeoutException($"Waited 30 s for: {what}.");
    }
}

/// <summary>The server refused a statement of the measured migration.</summary>
public sealed class StepRejectedException(string message) : Exception(message);

/// <param name="Case">The case.</param>
/// <param name="Variant">Its variant, or null.</param>
/// <param name="Before">Steps to execute and commit first.</param>
/// <param name="Step">The step to measure.</param>
public sealed record StepRun(LabCase Case, LabVariant? Variant, IReadOnlyList<SqlStep> Before, SqlStep Step);
