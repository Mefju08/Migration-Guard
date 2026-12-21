namespace MigrationGuard.Core;

/// <summary>
/// SQL Server provider profile. Only behaviors verified against Microsoft documentation are modeled
/// (rule facts policy); the key verified fact is that "ALTER TABLE acquires a schema modify (Sch-M)
/// lock on the table" for the duration of the change, and that WITH CHECK (the default for new
/// constraints) validates existing data. https://learn.microsoft.com/sql/t-sql/statements/alter-table-transact-sql
/// </summary>
public sealed class SqlServerProfile : ProviderProfile
{
    /// <summary>SQL Server 2012 made adding a NOT NULL column with a runtime-constant default an
    /// online, metadata-only operation — but only in Enterprise edition.</summary>
    private const int MetadataOnlyDefaultVersion = 2012;

    /// <summary>SQL Server 2016 added ONLINE = ON for many ALTER COLUMN actions.</summary>
    private const int OnlineAlterColumnVersion = 2016;

    public SqlServerProfile(int version) => Version = version;

    public int Version { get; }

    public override string DisplayName => "SQL Server";

    public override string ActiveProvider => "Microsoft.EntityFrameworkCore.SqlServer";

    // MC0003 — an offline index build (ONLINE = OFF, the default) applies table locks for its duration.
    // Downgraded to Warning: the docs note online index operations are edition-limited, and the exact
    // write-blocking for nonclustered indexes is nuanced. https://learn.microsoft.com/sql/t-sql/statements/create-index-transact-sql
    public override bool IndexCreationBlocksWrites => true;

    public override Severity IndexCreationSeverity => Severity.Warning;

    public override string? ConcurrentIndexSafeAlternative =>
        "Create the index WITH (ONLINE = ON) to avoid long-term table locks: configure it with " +
        "IsCreatedOnline() in the model, or use raw SQL. Online index operations are not available in every " +
        "SQL Server edition (typically Enterprise) — confirm for your edition.";

    public override string? NonBlockingIndexAnnotation => "SqlServer:Online";

    // MC0004 — ALTER TABLE holds a schema modification (Sch-M) lock for the duration; tightening
    // nullability must validate the data. Warning (not Error): the scan itself is not spelled out in the
    // docs, and ONLINE = ON exists from 2016 for many ALTER COLUMN actions.
    public override bool AnalyzesSetNotNull => true;

    public override Severity SetNotNullSeverity => Severity.Warning;

    public override string? SetNotNullRisk =>
        "On SQL Server, ALTER TABLE holds a schema modification (Sch-M) lock on the table for the duration of the change.";

    public override string? SetNotNullSafeAlternative =>
        Version >= OnlineAlterColumnVersion
            ? "Use ALTER TABLE ... ALTER COLUMN ... WITH (ONLINE = ON) (SQL Server 2016+) so the table " +
              "stays available during the change, and backfill NULLs beforehand in batches."
            : "Backfill NULLs in batches first, then apply the NOT NULL change in a maintenance window; " +
              "ONLINE = ON for ALTER COLUMN requires SQL Server 2016+.";

    // MC0006 — a new FK is validated against existing data (WITH CHECK is the default for new
    // constraints) while ALTER TABLE holds the Sch-M lock.
    public override bool AddForeignKeyValidatesUnderLock => true;

    public override string? AddForeignKeyRisk =>
        "New constraints are validated against existing data (WITH CHECK is the default) while ALTER TABLE " +
        "holds a schema modification (Sch-M) lock.";

    public override string? AddForeignKeySafeAlternative =>
        "Add the constraint WITH NOCHECK to skip validating existing rows, then validate later with " +
        "ALTER TABLE ... WITH CHECK CHECK CONSTRAINT. Note the documented cost: the query optimizer " +
        "ignores constraints defined WITH NOCHECK until they are re-checked.";

    // MC0018 — intentionally silent: the DROP INDEX docs describe ONLINE only for clustered-index
    // drops and state no long-term locking fact for the nonclustered drops EF migrations generate.
    // https://learn.microsoft.com/sql/t-sql/statements/drop-index-transact-sql

    // MC0008 — SQL Server lock timeout is set in milliseconds.
    public override string? LockTimeoutRecommendation =>
        "Set a lock timeout early in the migration: migrationBuilder.Sql(\"SET LOCK_TIMEOUT 5000\") (milliseconds).";

    // MC0011 — verified: from SQL Server 2012 Enterprise, adding a NOT NULL column with a
    // runtime-constant default is an online, metadata-only operation. The edition is not knowable from
    // config, so the operation is still flagged (Warning) — but the advice states the documented escape.
    public override bool AnalyzesAddNotNullColumnWithDefault => true;

    public override bool AddNotNullColumnWithDefaultRewrites(bool defaultIsConstant) => true;

    public override string? AddNotNullColumnWithDefaultSafeAlternative =>
        Version >= MetadataOnlyDefaultVersion
            ? "On SQL Server 2012+ Enterprise edition, adding a NOT NULL column with a runtime-constant " +
              "default is an online, metadata-only operation — verify your edition. Otherwise add the " +
              "column as nullable, backfill in batches, then add the NOT NULL constraint separately."
            : "Add the column as nullable, backfill in batches, then add the NOT NULL constraint separately.";

    // MC0012 — same verified mechanism as MC0006: WITH CHECK validation of existing data under Sch-M.
    public override bool AddCheckConstraintValidatesUnderLock => true;

    public override string? AddCheckConstraintRisk =>
        "New constraints are validated against existing data (WITH CHECK is the default) while ALTER TABLE " +
        "holds a schema modification (Sch-M) lock.";

    public override string? AddCheckConstraintSafeAlternative =>
        "Add the constraint WITH NOCHECK to skip validating existing rows, then validate later with " +
        "ALTER TABLE ... WITH CHECK CHECK CONSTRAINT. Note the documented cost: the query optimizer " +
        "ignores constraints defined WITH NOCHECK until they are re-checked.";
}
