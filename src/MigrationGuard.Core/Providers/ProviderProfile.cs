using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace MigrationGuard.Core;

/// <summary>
/// Provider-specific knowledge that rules consult so their advice matches the target database.
/// Every capability has a conservative virtual default (silent / no-op), so an unmodeled provider
/// runs only provider-agnostic rules and never guesses (SPEC §6, rule facts policy). Concrete
/// profiles override only the capabilities whose behavior is verified against official docs.
/// </summary>
public abstract class ProviderProfile
{
    /// <summary>Short provider name for messages, e.g. <c>"PostgreSQL"</c>.</summary>
    public abstract string DisplayName { get; }

    /// <summary>The EF Core <c>Migration.ActiveProvider</c> string used to build the operation model.</summary>
    public abstract string ActiveProvider { get; }

    /// <summary>True when schema changes are part of the migration's transaction, which then keeps their locks until
    /// it commits. MySQL commits every one of them on its own.</summary>
    public virtual bool SchemaChangesAreTransactional => false;

    /// <summary>True when every schema change commits what was before it and itself, so that a migration that fails in the
    /// middle keeps its first half.</summary>
    internal virtual bool CommitsEverySchemaChange => false;

    /// <summary>True when EF Core runs the operation outside of the migration's transaction. It commits what was before
    /// the operation, and what follows gets a new transaction.</summary>
    public virtual bool RunsOutsideTransaction(MigrationOperation operation, MigrationInfo migration) =>
        operation is SqlOperation { SuppressTransaction: true };

    /// <summary>The statement in the rule's safe alternative that works only in another transaction than the steps
    /// before it, or null when there is none. The report then says how to get one on EF Core 9.</summary>
    public virtual string? AdviceStatementForOwnTransaction(string ruleId) => null;

    // MC0003 — CREATE INDEX ------------------------------------------------
    public virtual bool IndexCreationBlocksWrites => false;
    public virtual string? ConcurrentIndexSafeAlternative => null;

    /// <summary>
    /// Provider annotation that, when <c>true</c>, makes the provider build the index without blocking
    /// writes (e.g. <c>Npgsql:CreatedConcurrently</c>), or null when the provider has none.
    /// </summary>
    public virtual string? NonBlockingIndexAnnotation => null;

    /// <summary>Why the server rejects an index with <see cref="NonBlockingIndexAnnotation"/>, or null when it builds
    /// it.</summary>
    public virtual string? NonBlockingIndexFailure => null;

    // MC0004 — ALTER COLUMN ... SET NOT NULL -------------------------------
    public virtual bool AnalyzesSetNotNull => false;
    public virtual Severity SetNotNullSeverity => Severity.Error;

    /// <summary>Provider-specific sentence describing why tightening nullability hurts (appended to the message).</summary>
    public virtual string? SetNotNullRisk => null;
    public virtual string? SetNotNullSafeAlternative => null;

    /// <summary>The same when one statement also changes the type of the column.</summary>
    /// <param name="typeChange">What the change of the type does to the table.</param>
    public virtual string? SetNotNullRiskWith(RewriteRisk typeChange) => SetNotNullRisk;

    /// <summary>True when the update that EF Core puts before SET NOT NULL, for a change with a default, reads the whole table
    /// even if the column cannot hold a NULL.</summary>
    public virtual bool BackfillReadsNotNullColumn => false;

    // MC0005 — ALTER COLUMN ... TYPE ---------------------------------------
    public virtual bool AnalyzesColumnTypeChange => false;

    /// <summary>
    /// The column type the provider chooses when the migration does not name one, or null when it depends on the
    /// provider package or its settings. Only what all measured packages agree on.
    /// </summary>
    public virtual string? DefaultColumnType(ColumnOperation column) => null;

    /// <summary>The length of a text or binary column. EF Core writes a column without a limit as -1, too.</summary>
    private protected static int? LengthLimit(ColumnOperation column) => column.MaxLength is < 0 ? null : column.MaxLength;

    /// <summary>A setting that changes the default type in a way the profiles do not follow, such as the precision of
    /// a date.</summary>
    private protected static bool HasUnmodeledSetting(ColumnOperation column) =>
        column.IsRowVersion
        || column.IsFixedLength == true
        || (column.Precision is not null && column.ClrType != typeof(decimal))
        || (column.MaxLength is not null && column.ClrType != typeof(string) && column.ClrType != typeof(byte[]));

    /// <summary>What the change means for the table. A type is null when neither the migration nor
    /// <see cref="DefaultColumnType"/> tells it, and the CLR type changes; the profile then decides.</summary>
    public virtual RewriteRisk ColumnTypeChangeRewrites(string? oldColumnType, string? newColumnType) => RewriteRisk.Certain;

    /// <summary>Provider-specific sentence describing why the type change hurts, and what a rewrite that is only
    /// possible depends on.</summary>
    public virtual string ColumnTypeChangeRisk(RewriteRisk rewrites) => rewrites == RewriteRisk.Certain
        ? "This rewrites the whole table under a heavy lock."
        : "This may rewrite the whole table under a heavy lock.";
    public virtual string? ColumnTypeChangeSafeAlternative => null;

    // MC0006 — ADD FOREIGN KEY ---------------------------------------------
    public virtual bool AddForeignKeyValidatesUnderLock => false;

    /// <summary>Provider-specific sentence describing why adding a foreign key hurts (appended to the message).</summary>
    public virtual string? AddForeignKeyRisk => null;
    public virtual string? AddForeignKeySafeAlternative => null;

    // MC0008 — lock_timeout ------------------------------------------------
    public virtual string? LockTimeoutRecommendation => null;

    // MC0010 — raw SQL ------------------------------------------------------
    /// <summary>True for a statement a safe alternative of this profile tells the user to write, and that lets others in
    /// while it works as long as nothing earlier in its transaction keeps a lock.</summary>
    internal virtual bool IsAdvisedOnlineStatement(string statement) => false;

    /// <summary>What to add to the notice when the SQL builds an index in a way that blocks writes, or null.</summary>
    internal virtual string? RawIndexHint(string sql) => null;

    /// <summary>True when a CREATE PROCEDURE, FUNCTION or TRIGGER takes everything up to the end of the batch as its body.</summary>
    internal virtual bool RoutineBodyEndsWithBatch => false;

    // MC0011 — ADD NOT NULL column with a default --------------------------
    public virtual bool AnalyzesAddNotNullColumnWithDefault => false;

    /// <param name="columnType">The store type of the new column, or null when nothing tells it.</param>
    /// <param name="defaultValueSql">The whole default expression, or null when the default is a constant value.</param>
    public virtual RewriteRisk AddNotNullColumnWithDefaultRewrites(string? columnType, string? defaultValueSql) =>
        RewriteRisk.Possible;
    public virtual Severity AddNotNullColumnWithDefaultSeverity => Severity.Warning;
    public virtual string? AddNotNullColumnWithDefaultSafeAlternative => null;

    // MC0012 — ADD CHECK CONSTRAINT ----------------------------------------
    public virtual bool AddCheckConstraintValidatesUnderLock => false;

    /// <summary>Provider-specific sentence describing why adding a CHECK constraint hurts.</summary>
    public virtual string? AddCheckConstraintRisk => null;
    public virtual string? AddCheckConstraintSafeAlternative => null;

    // MC0018 — DROP INDEX ---------------------------------------------------
    public virtual bool DropIndexLocksTable => false;
    public virtual Severity DropIndexSeverity => Severity.Error;

    /// <summary>Provider-specific sentence describing why dropping an index hurts.</summary>
    public virtual string? DropIndexRisk => null;
    public virtual string? ConcurrentDropIndexSafeAlternative => null;

    /// <summary>
    /// Lowest major version of the provider package that honors <see cref="NonBlockingIndexAnnotation"/>
    /// when dropping an index, or null when no version does. Older versions ignore the annotation there
    /// and generate a plain, blocking drop.
    /// </summary>
    public virtual int? NonBlockingDropIndexProviderMajorVersion => null;

    /// <summary>Provider-specific sentence describing why a new column that rewrites the table hurts (MC0013, MC0014).</summary>
    public virtual string AddColumnRewriteRisk => "This rewrites the entire table and its indexes.";

    // MC0013 — ADD stored generated column ---------------------------------
    public virtual bool AddStoredGeneratedColumnRewrites => false;
    public virtual string? AddStoredGeneratedColumnSafeAlternative => null;

    // MC0014 — ADD identity / auto-incrementing column ----------------------
    public virtual bool AddIdentityColumnRewrites => false;

    /// <summary>
    /// True when the new column is an identity or auto-increment one. EF Core has no property for that, only an
    /// annotation of the provider (e.g. Npgsql's <c>Npgsql:ValueGenerationStrategy</c>).
    /// </summary>
    public virtual bool IsIdentityColumn(ColumnOperation operation) => false;
    public virtual string? AddIdentityColumnSafeAlternative => null;

    // MC0015 — ADD UNIQUE CONSTRAINT ---------------------------------------
    public virtual bool AddUniqueConstraintLocksTable => false;

    /// <summary>Provider-specific sentence describing why adding a unique constraint hurts.</summary>
    public virtual string? AddUniqueConstraintRisk => null;
    public virtual string? AddUniqueConstraintSafeAlternative => null;

    // MC0016 — json column -------------------------------------------------
    /// <summary>True when the column type is one the provider's documentation discourages (PG's <c>json</c>).</summary>
    public virtual bool IsDiscouragedJsonColumnType(string? columnType) => false;
    public virtual string? JsonColumnSafeAlternative => null;

    // MC0019 — required column that is no longer mapped ----------------------
    /// <summary>Severity of an INSERT without a column that is NOT NULL and has no default.</summary>
    public virtual Severity InsertWithoutRequiredColumnSeverity => Severity.Warning;

    /// <summary>What such an INSERT does, as a sentence.</summary>
    public virtual string InsertWithoutRequiredColumnEffect => "Every INSERT of the new version into the table fails.";

    /// <summary>Severity of a NULL in a column that the running version requires.</summary>
    public virtual Severity NullInRequiredColumnSeverity => Severity.Warning;

    /// <summary>True when the server fills a NOT NULL column of this type although it has no default.</summary>
    internal virtual bool HasImplicitDefault(string? columnType) => false;

    /// <summary>True when a default can survive an AlterColumn that does not name one.</summary>
    internal virtual bool AlterColumnCanKeepDefault => true;
}
