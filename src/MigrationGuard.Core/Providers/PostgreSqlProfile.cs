namespace MigrationGuard.Core;

/// <summary>
/// PostgreSQL provider profile. Behaviors are sourced from the official PostgreSQL documentation
/// (see docs/rules/*.md). <paramref name="version"/> is the major version (e.g. 16); it drives
/// version-dependent rules such as MC0011.
/// </summary>
public sealed class PostgreSqlProfile : ProviderProfile
{
    /// <summary>PostgreSQL 11 made non-volatile <c>ADD COLUMN</c> defaults metadata-only.</summary>
    private const int FastDefaultColumnVersion = 11;

    public PostgreSqlProfile(int version) => Version = version;

    public int Version { get; }

    public override string DisplayName => "PostgreSQL";

    public override string ActiveProvider => "Npgsql.EntityFrameworkCore.PostgreSQL";

    // MC0003 — a plain CREATE INDEX locks the table against writes for the whole build.
    // https://www.postgresql.org/docs/current/sql-createindex.html
    public override bool IndexCreationBlocksWrites => true;

    public override string? ConcurrentIndexSafeAlternative =>
        "Build the index without holding a write lock: migrationBuilder.Sql(\"CREATE INDEX CONCURRENTLY ...\", " +
        "suppressTransaction: true). CONCURRENTLY cannot run inside a transaction.";

    // MC0004 — SET NOT NULL scans the whole table (under ACCESS EXCLUSIVE) unless a valid CHECK
    // constraint already proves no NULL exists. https://www.postgresql.org/docs/current/sql-altertable.html
    public override bool SetNotNullScansTable => true;

    public override string? SetNotNullSafeAlternative =>
        "ADD CONSTRAINT ... CHECK (col IS NOT NULL) NOT VALID, then VALIDATE CONSTRAINT (weaker lock), " +
        "then SET NOT NULL (skips the scan when a valid CHECK exists), then drop the CHECK.";

    // MC0005 — changing a column type rewrites the table unless the change is binary-coercible.
    public override bool AnalyzesColumnTypeChange => true;

    public override string? ColumnTypeChangeSafeAlternative =>
        "Add a new column of the target type, backfill in batches, switch reads/writes, then drop the old " +
        "column across separate releases — a type change rewrites the table under ACCESS EXCLUSIVE.";

    // Verified no-rewrite (binary-coercible) cases per the docs: varchar -> text, and widening/removing a
    // varchar length limit. Everything else (e.g. int -> bigint) is treated as a rewrite.
    public override bool ColumnTypeChangeRequiresRewrite(string? oldColumnType, string? newColumnType)
    {
        if (oldColumnType is null || newColumnType is null)
            return true;

        PgTextType? oldType = PgTextType.TryParse(oldColumnType);
        PgTextType? newType = PgTextType.TryParse(newColumnType);
        if (oldType is null || newType is null)
            return true;

        if (oldType.IsVarchar && newType.IsText)
            return false;

        if (oldType.IsVarchar && newType.IsVarchar &&
            (newType.Length is null || (oldType.Length is not null && newType.Length >= oldType.Length)))
            return false;

        return true;
    }

    // MC0006 — validating a new foreign key scans existing rows under SHARE ROW EXCLUSIVE.
    public override bool AddForeignKeyValidatesUnderLock => true;

    public override string? AddForeignKeySafeAlternative =>
        "Add the foreign key with NOT VALID, then run VALIDATE CONSTRAINT (SHARE UPDATE EXCLUSIVE) as a " +
        "separate step so writers are not blocked during validation.";

    // MC0008 — recommended first statement when touching a large table.
    public override string? LockTimeoutRecommendation =>
        "Set a lock timeout as the first statement: migrationBuilder.Sql(\"SET lock_timeout = '5s'\").";

    // MC0011 — a NOT NULL column with a non-volatile default is metadata-only on PostgreSQL 11+.
    public override bool AnalyzesAddNotNullColumnWithDefault => true;

    public override bool AddNotNullColumnWithDefaultRewrites(bool defaultIsConstant) =>
        !(Version >= FastDefaultColumnVersion && defaultIsConstant);

    public override string? AddNotNullColumnWithDefaultSafeAlternative =>
        "On PostgreSQL 11+ use a non-volatile (constant) default — it is metadata-only. Otherwise add the " +
        "column nullable, backfill in batches, then add the NOT NULL constraint separately.";
}
