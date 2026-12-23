using Microsoft.EntityFrameworkCore.Migrations.Operations;
using MigrationGuard.Core.Release;

namespace MigrationGuard.Core;

/// <summary>
/// Per-run context handed to every rule. Carries the resolved provider profile and the set of
/// tables the user declared "large" (stricter rules apply). Rules read only this; engine-level
/// concerns (severity overrides, baseline) live in <see cref="AnalysisOptions"/>.
/// </summary>
public sealed class AnalysisContext
{
    public AnalysisContext(ProviderProfile provider, IEnumerable<string>? largeTables = null)
    {
        Provider = provider ?? throw new ArgumentNullException(nameof(provider));
        LargeTables = largeTables is null
            ? new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            : new HashSet<string>(largeTables, StringComparer.OrdinalIgnoreCase);
    }

    public ProviderProfile Provider { get; }

    /// <summary>Case-insensitive set of table names the user flagged as large.</summary>
    public IReadOnlySet<string> LargeTables { get; }

    private IReadOnlyList<MigrationInfo> DeployedTogether { get; init; } = [];

    /// <summary>The release that runs on the database; null when none was given.</summary>
    internal ReleaseContext? Release { get; init; }

    /// <summary>What MC0019 reports; null when nobody looked for it.</summary>
    internal ColumnsLeftBehind? LeftBehind { get; init; }

    /// <summary>The columns before the changes of the run, or null outside of one.</summary>
    private Lazy<IReadOnlyDictionary<MigrationOperation, ColumnDefinition>>? Columns { get; init; }

    /// <summary>What the operations before <paramref name="alter"/> say about its column, or null when they do not tell.</summary>
    internal ColumnDefinition? ColumnBefore(MigrationInfo migration, AlterColumnOperation alter) =>
        (Columns?.Value ?? ColumnHistory.Read([migration])).GetValueOrDefault(alter);

    /// <summary>
    /// The operations that run in the same transaction as <paramref name="operation"/> (an <c>Up</c> operation of
    /// <paramref name="migration"/>), in order and including it. A statement that runs outside of the transaction ends
    /// it. On EF Core 9 the transaction can span several migrations, but only when the caller said that they are
    /// deployed together (<see cref="AnalysisOptions.DeployedTogether"/>). Where the database commits every schema
    /// change on its own, as MySQL does, this is the whole migration.
    /// </summary>
    public IReadOnlyList<TransactionOperation> TransactionOf(MigrationInfo migration, MigrationOperation operation)
    {
        ArgumentNullException.ThrowIfNull(migration);
        ArgumentNullException.ThrowIfNull(operation);
        if (!migration.UpOperations.Contains(operation))
            throw new ArgumentException($"The operation is not one of the Up operations of {migration.Id}.", nameof(operation));

        if (!Provider.SchemaChangesAreTransactional)
            return [.. migration.UpOperations.Select(op => new TransactionOperation(migration, op))];

        IReadOnlyList<MigrationInfo> deployment = DeployedTogether.Contains(migration) ? DeployedTogether : [migration];
        return MigrationTransactions.Split(deployment, Provider)
            .First(transaction => transaction.Any(o => ReferenceEquals(o.Operation, operation)));
    }

    /// <summary>The same context for a run whose migrations are deployed by one command.</summary>
    internal AnalysisContext ForDeploymentOf(IReadOnlyList<MigrationInfo> migrations) =>
        new(Provider, LargeTables) { DeployedTogether = migrations, Columns = Columns, Release = Release, LeftBehind = LeftBehind };

    /// <summary>The same context for a run that knows what happened before.</summary>
    /// <param name="migrations">All of them, in the order they are deployed.</param>
    internal AnalysisContext WithHistory(IReadOnlyList<MigrationInfo> migrations) =>
        new(Provider, LargeTables)
        {
            DeployedTogether = DeployedTogether,
            Columns = new Lazy<IReadOnlyDictionary<MigrationOperation, ColumnDefinition>>(() => ColumnHistory.Read(migrations)),
            Release = Release,
            LeftBehind = LeftBehind,
        };

    /// <summary>The same context with what the models of the migrations say.</summary>
    internal AnalysisContext With(ReleaseContext? release, ColumnsLeftBehind? leftBehind) =>
        new(Provider, LargeTables)
        {
            DeployedTogether = DeployedTogether,
            Columns = Columns,
            Release = release,
            LeftBehind = leftBehind,
        };

    public bool IsLargeTable(string? table) => table is not null && LargeTables.Contains(table);
}
