using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace MigrationGuard.Core;

/// <summary>
/// Splits migrations into the transactions EF Core deploys them in. Measured with <c>Migrate()</c> on EF Core 8, 9,
/// 10 and 11 (docs/evidence/lock-matrix.md).
/// </summary>
internal static class MigrationTransactions
{
    /// <summary>The version that runs all pending migrations in one transaction; the others give each its own.
    /// https://learn.microsoft.com/ef/core/what-is-new/ef-core-9.0/breaking-changes#migrations-single-transaction</summary>
    private const int SharedTransactionEfCoreMajor = 9;

    /// <param name="migrations">In the order they are deployed.</param>
    /// <param name="provider">The target database.</param>
    public static IEnumerable<IReadOnlyList<TransactionOperation>> Split(
        IEnumerable<MigrationInfo> migrations, ProviderProfile provider)
    {
        var open = new List<TransactionOperation>();
        bool interrupted = false;
        foreach (MigrationInfo migration in migrations)
        {
            // After a statement outside the transaction, EF Core 9 also gives the next migration a new one.
            if (open.Count > 0 && (interrupted || migration.EfCoreVersion?.Major != SharedTransactionEfCoreMajor))
            {
                yield return open;
                open = [];
            }

            interrupted = false;
            foreach (MigrationOperation operation in migration.UpOperations)
            {
                var current = new TransactionOperation(migration, operation);
                if (!provider.RunsOutsideTransaction(operation, migration))
                {
                    open.Add(current);
                    continue;
                }

                if (open.Count > 0)
                    yield return open;
                yield return [current];
                open = [];
                interrupted = true;
            }
        }

        if (open.Count > 0)
            yield return open;
    }

    /// <summary>
    /// Completes an advice that works only when its steps are in separate transactions. The next migration is enough,
    /// except on EF Core 9 or when the version is unknown.
    /// </summary>
    public static string? CompleteAdvice(string? advice, string ruleId, MigrationInfo migration, ProviderProfile provider) =>
        advice is not null
        && provider.AdviceStatementForOwnTransaction(ruleId) is { } statement
        && migration.EfCoreVersion?.Major is null or SharedTransactionEfCoreMajor
            ? advice + " EF Core 9 runs all pending migrations in one transaction: there, add suppressTransaction: true to " +
              $"{statement}, or deploy that migration separately."
            : advice;
}
