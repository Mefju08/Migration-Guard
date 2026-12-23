using Microsoft.EntityFrameworkCore.Migrations.Operations;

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

    public override bool SchemaChangesAreTransactional => true;

    internal override string? RawIndexHint(string sql) =>
        Ops.LooksLikeCreateIndex(sql) && !Ops.Mentions(sql, "CONCURRENTLY")
            ? "the SQL appears to CREATE INDEX without CONCURRENTLY."
            : null;

    // PostgreSQL rejects CONCURRENTLY in a transaction.
    public override bool RunsOutsideTransaction(MigrationOperation operation, MigrationInfo migration) => operation switch
    {
        CreateIndexOperation => Ops.HasTrueAnnotation(operation, NonBlockingIndexAnnotation),
        DropIndexOperation drop => Ops.DropsIndexWithoutBlocking(drop, migration, this),
        _ => base.RunsOutsideTransaction(operation, migration),
    };

    // Measured: in one transaction, the ACCESS EXCLUSIVE or SHARE ROW EXCLUSIVE lock of ADD CONSTRAINT ... NOT VALID is
    // held through VALIDATE CONSTRAINT.
    public override string? AdviceStatementForOwnTransaction(string ruleId) =>
        ruleId is RuleIds.MC0004 or RuleIds.MC0006 or RuleIds.MC0012 ? "VALIDATE CONSTRAINT" : null;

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

    // Measured: the lock is strong, but it does not last longer on a larger table.
    public override Severity DropIndexSeverity => Severity.Warning;

    public override string? DropIndexRisk =>
        "On PostgreSQL a normal DROP INDEX acquires an ACCESS EXCLUSIVE lock on the table and keeps it until the transaction ends. " +
        "The drop itself is quick, but it waits for running queries, and every new query then waits behind it.";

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

    /// <summary>PostgreSQL 17 leaves out a condition on NULL in a column that is NOT NULL.</summary>
    private const int NotNullAwarePlannerVersion = 17;

    // Measured: the provider writes ALTER COLUMN ... TYPE before the update, so the scan runs under ACCESS EXCLUSIVE.
    public override bool BackfillReadsNotNullColumn => Version < NotNullAwarePlannerVersion;

    public override string? SetNotNullSafeAlternative =>
        "ADD CONSTRAINT ... CHECK (col IS NOT NULL) NOT VALID, then VALIDATE CONSTRAINT in the next migration " +
        "(weaker lock), then SET NOT NULL and drop the CHECK in the one after it (a valid CHECK saves the scan). " +
        "In one migration, the lock of the first step would be held through the validation.";

    // MC0005 — changing a column type rewrites the table unless the change is binary-coercible.
    public override bool AnalyzesColumnTypeChange => true;

    public override string? ColumnTypeChangeSafeAlternative =>
        "Add a new column of the target type, backfill in batches, switch reads/writes, then drop the old " +
        "column across separate releases — a type change rewrites the table under ACCESS EXCLUSIVE.";

    // Measured with the SQL generators of Npgsql 8 and 11 (DefaultColumnTypeTests). DateTime is left out: it was
    // "timestamp without time zone" before Npgsql 6, and a switch brings that back.
    public override string? DefaultColumnType(ColumnOperation column)
    {
        if (HasUnmodeledSetting(column))
            return null;

        Type type = column.ClrType;
        return type switch
        {
            _ when type == typeof(bool) => "boolean",
            _ when type == typeof(short) => "smallint",
            _ when type == typeof(int) => "integer",
            _ when type == typeof(long) => "bigint",
            _ when type == typeof(float) => "real",
            _ when type == typeof(double) => "double precision",
            _ when type == typeof(decimal) => (column.Precision, column.Scale) switch
            {
                (null, _) => "numeric",
                ({ } precision, null) => $"numeric({precision})",
                ({ } precision, { } scale) => $"numeric({precision},{scale})",
            },
            _ when type == typeof(Guid) => "uuid",
            _ when type == typeof(string) => LengthLimit(column) is { } length ? $"character varying({length})" : "text",
            _ when type == typeof(byte[]) => "bytea",
            _ when type == typeof(DateOnly) => "date",
            _ when type == typeof(TimeSpan) => "interval",
            _ when type == typeof(DateTimeOffset) => "timestamp with time zone",
            _ => null,
        };
    }

    // Verified no-rewrite cases only. Two sources:
    // - ALTER TABLE docs (binary-coercible): text <-> varchar.
    // - PostgreSQL 9.2 release notes: "Increasing the length limit for a varchar or varbit column, or
    //   removing the limit altogether, no longer requires a table rewrite. Similarly, increasing the
    //   allowable precision of a numeric column, or changing a column from constrained numeric to
    //   unconstrained numeric ... Table rewrites are also avoided in similar cases involving the
    //   interval, timestamp, and timestamptz types."
    // Everything else (e.g. int -> bigint) is treated as a rewrite.
    public override RewriteRisk ColumnTypeChangeRewrites(string? oldColumnType, string? newColumnType)
    {
        PgColumnType? oldType = PgColumnType.TryParse(oldColumnType);
        PgColumnType? newType = PgColumnType.TryParse(newColumnType);
        if (oldType is null || newType is null)
            return RewriteRisk.Certain;

        // Two names of one type, such as int and integer.
        if (oldType.BaseName == newType.BaseName && oldType.Modifiers.SequenceEqual(newType.Modifiers))
            return RewriteRisk.None;

        // text <-> varchar are binary-coercible; a limited varchar -> text also just drops the limit.
        if (oldType.BaseName == "character varying" && newType.BaseName == "text")
            return RewriteRisk.None;
        if (oldType.BaseName == "text" && newType.BaseName is "character varying" && newType.IsUnconstrained)
            return RewriteRisk.None;

        bool sameType = oldType.BaseName == newType.BaseName;
        if (!sameType && !(IsTimestamp(oldType) && IsTimestamp(newType)))
            return RewriteRisk.Certain;

        if (!IsDocumentedNoRewriteWidening(oldType, newType))
            return RewriteRisk.Certain;

        return sameType ? RewriteRisk.None : RewriteRisk.Possible;
    }

    // Measured: with the session's time zone set to UTC both types hold the same value and nothing is rewritten.
    public override string ColumnTypeChangeRisk(RewriteRisk rewrites) => rewrites == RewriteRisk.Possible
        ? "This rewrites the whole table under a heavy lock, unless the time zone of the session is UTC. " +
          "Set the zone in the migration (SET LOCAL TIME ZONE '...'), because the values are converted with it."
        : base.ColumnTypeChangeRisk(rewrites);

    private static bool IsTimestamp(PgColumnType type) =>
        type.BaseName is "timestamp without time zone" or "timestamp with time zone";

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
        "Add the foreign key with NOT VALID, then run VALIDATE CONSTRAINT (SHARE UPDATE EXCLUSIVE) in the next " +
        "migration. In the same one, the lock of the first step would block writers through the validation.";

    // MC0008 — recommended first statement when touching a large table.
    public override string? LockTimeoutRecommendation =>
        "Set a lock timeout as the first statement: migrationBuilder.Sql(\"SET lock_timeout = '5s'\").";

    // MC0011 — "When a column is added with ADD COLUMN and a non-volatile DEFAULT is specified, the default value is
    // evaluated at the time of the statement and the result stored in the table's metadata" (PostgreSQL 11+).
    public override bool AnalyzesAddNotNullColumnWithDefault => true;

    public override RewriteRisk AddNotNullColumnWithDefaultRewrites(string? columnType, string? defaultValueSql) =>
        Version < FastDefaultColumnVersion ? RewriteRisk.Certain
        : defaultValueSql is null ? RewriteRisk.None
        : PgDefaultExpression.Rewrites(defaultValueSql);

    public override string? AddNotNullColumnWithDefaultSafeAlternative =>
        "On PostgreSQL 11+ a constant, or an expression evaluated once such as now(), does not rewrite the table. " +
        "Otherwise add the column nullable and without the default, set the default, backfill in batches, then make " +
        "it NOT NULL the way MC0004 describes: a plain SET NOT NULL would scan the table under an ACCESS EXCLUSIVE lock.";

    // MC0012 — ADD CONSTRAINT ... CHECK scans the table; most ADD table_constraint forms take
    // ACCESS EXCLUSIVE. NOT VALID skips the scan; VALIDATE CONSTRAINT then uses SHARE UPDATE EXCLUSIVE.
    public override bool AddCheckConstraintValidatesUnderLock => true;

    public override string? AddCheckConstraintRisk =>
        "Validating existing rows scans the table under an ACCESS EXCLUSIVE lock.";

    public override string? AddCheckConstraintSafeAlternative =>
        "Add the constraint with NOT VALID (the scan is skipped), then run VALIDATE CONSTRAINT (SHARE UPDATE " +
        "EXCLUSIVE) in the next migration. In the same one, the lock of the first step would be held through the validation.";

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

    public override bool IsIdentityColumn(ColumnOperation operation) =>
        Ops.HasIdentityStrategy(operation, "Npgsql:ValueGenerationStrategy");

    public override string? AddIdentityColumnSafeAlternative =>
        "Adding an identity column rewrites the table. Add a plain nullable column, attach a sequence with " +
        "SET DEFAULT nextval('...') and backfill the existing rows in batches. If it has to be an identity, make " +
        "the column NOT NULL the way MC0004 describes, then replace the default with ADD GENERATED BY DEFAULT AS " +
        "IDENTITY that starts above the highest value.";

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

    // MC0019 — measured: SQLSTATE 23502, and InvalidCastException when the old version reads the NULL.
    public override Severity InsertWithoutRequiredColumnSeverity => Severity.Error;

    public override Severity NullInRequiredColumnSeverity => Severity.Error;
}
