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

    /// <summary>PostgreSQL 18 added virtual generated columns and made them the default kind.</summary>
    private const int VirtualGeneratedColumnVersion = 18;

    /// <summary>EF Core wraps every statement of an idempotent script in a <c>DO</c> block, where PostgreSQL
    /// rejects CONCURRENTLY — whether it comes from raw SQL or from the provider.</summary>
    private const string NoIdempotentScript =
        "PostgreSQL also rejects it in a script generated with --idempotent: deploy with a plain script, " +
        "'dotnet ef database update' or a migration bundle.";

    public PostgreSqlProfile(int version) => Version = version;

    public int Version { get; }

    public override string DisplayName => "PostgreSQL";

    public override string ActiveProvider => "Npgsql.EntityFrameworkCore.PostgreSQL";

    // MC0003 — a plain CREATE INDEX locks the table against writes for the whole build.
    // https://www.postgresql.org/docs/current/sql-createindex.html
    public override bool IndexCreationBlocksWrites => true;

    public override string? ConcurrentIndexSafeAlternative =>
        "Build the index without holding a write lock: configure it with IsCreatedConcurrently() in the model, " +
        "or use migrationBuilder.Sql(\"CREATE INDEX CONCURRENTLY ...\", suppressTransaction: true). " +
        "CONCURRENTLY cannot run inside a transaction. " + NoIdempotentScript;

    // Npgsql's MigrationsSqlGenerator appends CONCURRENTLY and suppresses the transaction when this is true.
    public override string? NonBlockingIndexAnnotation => "Npgsql:CreatedConcurrently";

    // MC0018 — "A normal DROP INDEX acquires an ACCESS EXCLUSIVE lock on the table, blocking other
    // accesses until the index drop can be completed." https://www.postgresql.org/docs/current/sql-dropindex.html
    public override bool DropIndexLocksTable => true;

    public override string? DropIndexRisk =>
        "On PostgreSQL a normal DROP INDEX acquires an ACCESS EXCLUSIVE lock on the table, blocking " +
        "other accesses until the drop completes.";

    public override string? ConcurrentDropIndexSafeAlternative =>
        "Drop the index without blocking: migrationBuilder.Sql(\"DROP INDEX CONCURRENTLY ...\", " +
        "suppressTransaction: true). With Npgsql EF 11 or newer, removing an index configured with " +
        "IsCreatedConcurrently() generates it for you; older versions block. CONCURRENTLY cannot run inside " +
        "a transaction, cannot drop indexes backing UNIQUE/PRIMARY KEY constraints, and does not work on " +
        "partitioned tables. " + NoIdempotentScript;

    // Checked: Npgsql EF 8.0.11, 10.0.3 and 10.0.4 ignore the annotation on DropIndexOperation and generate
    // a plain DROP INDEX; 11.0.0 generates DROP INDEX CONCURRENTLY.
    public override int? NonBlockingDropIndexProviderMajorVersion => 11;

    // MC0004 — SET NOT NULL scans the whole table (under ACCESS EXCLUSIVE) unless a valid CHECK
    // constraint already proves no NULL exists. https://www.postgresql.org/docs/current/sql-altertable.html
    public override bool AnalyzesSetNotNull => true;

    public override string? SetNotNullRisk =>
        "On PostgreSQL this scans the whole table under an ACCESS EXCLUSIVE lock.";

    public override string? SetNotNullSafeAlternative =>
        "ADD CONSTRAINT ... CHECK (col IS NOT NULL) NOT VALID, then VALIDATE CONSTRAINT (weaker lock), " +
        "then SET NOT NULL (skips the scan when a valid CHECK exists), then drop the CHECK.";

    // MC0005 — changing a column type rewrites the table unless the change is binary-coercible.
    public override bool AnalyzesColumnTypeChange => true;

    public override string? ColumnTypeChangeSafeAlternative =>
        "Add a new column of the target type, backfill in batches, switch reads/writes, then drop the old " +
        "column across separate releases — a type change rewrites the table under ACCESS EXCLUSIVE.";

    // Verified no-rewrite cases only. Two sources:
    // - ALTER TABLE docs (binary-coercible): text <-> varchar.
    // - PostgreSQL 9.2 release notes: "Increasing the length limit for a varchar or varbit column, or
    //   removing the limit altogether, no longer requires a table rewrite. Similarly, increasing the
    //   allowable precision of a numeric column, or changing a column from constrained numeric to
    //   unconstrained numeric ... Table rewrites are also avoided in similar cases involving the
    //   interval, timestamp, and timestamptz types."
    // Everything else (e.g. int -> bigint) is treated as a rewrite.
    public override bool ColumnTypeChangeRequiresRewrite(string? oldColumnType, string? newColumnType)
    {
        PgColumnType? oldType = PgColumnType.TryParse(oldColumnType);
        PgColumnType? newType = PgColumnType.TryParse(newColumnType);
        if (oldType is null || newType is null)
            return true;

        // text <-> varchar are binary-coercible; a limited varchar -> text also just drops the limit.
        if (oldType.BaseName == "character varying" && newType.BaseName == "text")
            return false;
        if (oldType.BaseName == "text" && newType.BaseName is "character varying" && newType.IsUnconstrained)
            return false;

        if (oldType.BaseName != newType.BaseName)
            return true;

        return !IsDocumentedNoRewriteWidening(oldType, newType);
    }

    private static readonly HashSet<string> WideningSafeTypes = new(StringComparer.Ordinal)
    {
        "character varying",
        "bit varying",
        "numeric",
        "interval",
        "timestamp without time zone",
        "timestamp with time zone",
    };

    private static bool IsDocumentedNoRewriteWidening(PgColumnType oldType, PgColumnType newType)
    {
        if (!WideningSafeTypes.Contains(oldType.BaseName))
            return false;

        if (newType.IsUnconstrained)
            return true;   // "removing the limit altogether"

        if (oldType.IsUnconstrained)
            return false;  // adding a limit narrows the type — not covered by the citation

        if (oldType.BaseName == "numeric")
        {
            // "increasing the allowable precision of a numeric column" — scale change is not covered.
            int oldScale = oldType.Modifiers.Count > 1 ? oldType.Modifiers[1] : 0;
            int newScale = newType.Modifiers.Count > 1 ? newType.Modifiers[1] : 0;
            return newScale == oldScale && newType.Modifiers[0] >= oldType.Modifiers[0];
        }

        return newType.Modifiers[0] >= oldType.Modifiers[0];
    }

    // MC0006 — validating a new foreign key scans existing rows under SHARE ROW EXCLUSIVE.
    public override bool AddForeignKeyValidatesUnderLock => true;

    public override string? AddForeignKeyRisk =>
        "Validating existing rows takes a SHARE ROW EXCLUSIVE lock that blocks writes on both tables.";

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

    // MC0012 — ADD CONSTRAINT ... CHECK scans the table; most ADD table_constraint forms take
    // ACCESS EXCLUSIVE. NOT VALID skips the scan; VALIDATE CONSTRAINT then uses SHARE UPDATE EXCLUSIVE.
    public override bool AddCheckConstraintValidatesUnderLock => true;

    public override string? AddCheckConstraintRisk =>
        "Validating existing rows scans the table under an ACCESS EXCLUSIVE lock.";

    public override string? AddCheckConstraintSafeAlternative =>
        "Add the constraint with NOT VALID (the scan is skipped and it commits immediately), then run " +
        "VALIDATE CONSTRAINT separately — validation takes only a SHARE UPDATE EXCLUSIVE lock.";

    // MC0013 / MC0014 — "Adding a column with a volatile DEFAULT ..., a stored generated column, an
    // identity column, or a column with a domain data type that has constraints will cause the entire
    // table and its indexes to be rewritten." https://www.postgresql.org/docs/current/sql-altertable.html
    public override bool AddStoredGeneratedColumnRewrites => true;

    // The "virtual generated column never requires a rewrite" escape only exists from PostgreSQL 18,
    // which added virtual generated columns and made them the default kind. Suggesting it on older
    // majors would be unactionable advice.
    public override string? AddStoredGeneratedColumnSafeAlternative =>
        Version >= VirtualGeneratedColumnVersion
            ? "Adding a stored generated column rewrites the table. Use a virtual generated column " +
              "(PostgreSQL 18+, the default kind) — it never requires a rewrite — or add a plain column " +
              "and backfill it in batches."
            : "Adding a stored generated column rewrites the table. Add a plain column and backfill it " +
              "in batches; virtual generated columns, which need no rewrite, require PostgreSQL 18+.";

    public override bool AddIdentityColumnRewrites => true;

    public override string? IdentityValueGenerationAnnotation => "Npgsql:ValueGenerationStrategy";

    public override string? AddIdentityColumnSafeAlternative =>
        "Adding an identity column rewrites the table. Add a plain nullable column, backfill it in " +
        "batches, then attach the identity/sequence in a separate migration.";

    // MC0015 — "Although most forms of ADD table_constraint require an ACCESS EXCLUSIVE lock,
    // ADD FOREIGN KEY requires only a SHARE ROW EXCLUSIVE lock." -> ADD UNIQUE takes ACCESS EXCLUSIVE.
    public override bool AddUniqueConstraintLocksTable => true;

    public override string? AddUniqueConstraintRisk =>
        "On PostgreSQL ADD UNIQUE takes an ACCESS EXCLUSIVE lock, blocking reads and writes while the constraint is built.";

    public override string? AddUniqueConstraintSafeAlternative =>
        "Build the index first with CREATE UNIQUE INDEX CONCURRENTLY, then attach it with " +
        "ALTER TABLE ... ADD CONSTRAINT ... UNIQUE USING INDEX (a documented form that bases the " +
        "constraint on an existing unique index).";

    // MC0016 — "most applications should prefer to store JSON data as jsonb" and "jsonb also supports
    // indexing". https://www.postgresql.org/docs/current/datatype-json.html
    public override bool IsDiscouragedJsonColumnType(string? columnType) =>
        string.Equals(columnType?.Trim(), "json", StringComparison.OrdinalIgnoreCase);

    public override string? JsonColumnSafeAlternative =>
        "Prefer jsonb: the PostgreSQL documentation recommends it for most applications and it supports indexing.";
}
