using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace MigrationGuard.Core;

/// <summary>An operation of <see cref="AnalysisContext.TransactionOf"/>.</summary>
/// <param name="Migration">The migration the operation belongs to.</param>
/// <param name="Operation">The operation.</param>
public sealed record TransactionOperation(MigrationInfo Migration, MigrationOperation Operation);
