using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace MigrationGuard.Core;

/// <summary>
/// SQL Server provider profile. Its facts come from Microsoft's documentation and from the lock lab, which measured
/// SQL Server 2017 to 2025 with and without the features of Enterprise edition (docs/evidence/lock-matrix.md). The key
/// one: ALTER TABLE holds a schema modification (Sch-M) lock until the transaction ends.
/// https://learn.microsoft.com/sql/t-sql/statements/alter-table-transact-sql
/// </summary>
public sealed class SqlServerProfile : ProviderProfile
{
    /// <summary>SQL Server 2012 made adding a NOT NULL column with a runtime-constant default an
    /// online, metadata-only operation — but only in Enterprise edition.</summary>
    private const int MetadataOnlyDefaultVersion = 2012;

    /// <summary>SQL Server 2016 added ONLINE = ON for many ALTER COLUMN actions.</summary>
    private const int OnlineAlterColumnVersion = 2016;

    private const string SchemaLock = "a schema modification (Sch-M) lock, which blocks reads and writes";

    // Measured: the lock an online operation ends with stays until the transaction ends, and so does every earlier one.
    private const string OutsideOtherWork = "as raw SQL with suppressTransaction: true, or alone in its migration";

    private const string StandardHasNoOnline = "Standard edition has no online operations.";

    // Tried on SQL Server 2025. EF Core drops and creates the indexes and the default itself, raw SQL does not.
    private const string RefusedForDependents =
        " The statement ends with error 5074 while an index, a key or a default uses the column: drop these first and create them again.";

    private const string ValidatesUnderLock =
        "New constraints are validated against existing data (WITH CHECK is the default) under " + SchemaLock + ".";

    // Measured: both steps take Sch-M, and the second one reads the whole table.
    private const string ValidateLater =
        "Add the constraint WITH NOCHECK to skip validating existing rows, and validate it later with " +
        "ALTER TABLE ... WITH CHECK CHECK CONSTRAINT in a maintenance window: this second step takes the same lock and " +
        "reads every row, so the cost only moves. Until then the query optimizer ignores the constraint.";

    private const string NewColumnInBatches =
        "Add a new column of the target type, backfill in batches, switch reads/writes, then drop the old column across " +
        "separate releases";

    public SqlServerProfile(int version, SqlServerEdition? edition = null) => (Version, Edition) = (version, edition);

    public int Version { get; }

    /// <summary>Null when nobody configured it: a migration does not tell the edition it runs on.</summary>
    public SqlServerEdition? Edition { get; }

    public override string DisplayName => "SQL Server";

    public override string ActiveProvider => "Microsoft.EntityFrameworkCore.SqlServer";

    public override bool SchemaChangesAreTransactional => true;

    internal override bool RoutineBodyEndsWithBatch => true;

    internal override string? RawIndexHint(string sql) =>
        !Ops.LooksLikeCreateIndex(sql) || SqlServerOnlineStatement.HasOnlineOption(sql) ? null
        : HasNoOnlineOperations ? "the SQL appears to CREATE INDEX, which blocks writes until the index is built."
        : "the SQL appears to CREATE INDEX without ONLINE = ON.";

    private bool HasNoOnlineOperations => Edition == SqlServerEdition.Standard;

    private bool AltersColumnsOnline => Version >= OnlineAlterColumnVersion && !HasNoOnlineOperations;

    /// <summary>Completes an advice with ONLINE = ON for a reader whose edition is not configured.</summary>
    private string UnlessEnterprise(string otherwise) => Edition == SqlServerEdition.Enterprise
        ? ""
        : " Only an edition with the features of Enterprise has online operations; any other one fails with error 1712, so " +
          $"there {otherwise}.";

    // "Alone in its migration" is not enough where several migrations share a transaction.
    public override string? AdviceStatementForOwnTransaction(string ruleId) => ruleId switch
    {
        _ when HasNoOnlineOperations => null,
        RuleIds.MC0004 or RuleIds.MC0005 when !AltersColumnsOnline => null,
        RuleIds.MC0003 or RuleIds.MC0004 or RuleIds.MC0005 or RuleIds.MC0015 => "the raw SQL with ONLINE = ON",
        _ => null,
    };

    // MC0003 — an offline index build (ONLINE = OFF, the default) blocks writes until the transaction ends.
    // https://learn.microsoft.com/sql/t-sql/statements/create-index-transact-sql
    public override bool IndexCreationBlocksWrites => true;

    public override string? ConcurrentIndexSafeAlternative => HasNoOnlineOperations
        ? "Create the index in a maintenance window and without IsCreatedOnline(): " + StandardHasNoOnline
        : "Create the index WITH (ONLINE = ON): configure it with IsCreatedOnline() in the model and leave it alone in its " +
          "migration, or use raw SQL with suppressTransaction: true." + UnlessEnterprise("create the index in a maintenance window");

    public override string? NonBlockingIndexAnnotation => "SqlServer:Online";

    // Measured on every version, in Express and, on SQL Server 2025, in Standard Developer.
    public override string? NonBlockingIndexFailure => HasNoOnlineOperations
        ? "The migration fails with error 1712: the index is configured with IsCreatedOnline(), and Standard, the configured " +
          "edition, has no online operations."
        : null;

    // MC0004 — tightening nullability reads every row, or rewrites it, under Sch-M.
    public override bool AnalyzesSetNotNull => true;

    public override string? SetNotNullRisk => $"On SQL Server this reads every row under {SchemaLock}.";

    public override string? SetNotNullSafeAlternative =>
        "Backfill NULLs in batches first. " + (AltersColumnsOnline
            ? $"Then use ALTER TABLE ... ALTER COLUMN ... WITH (ONLINE = ON) (SQL Server 2016+) {OutsideOtherWork}." +
              RefusedForDependents + UnlessEnterprise("make the change in a maintenance window")
            : "Then make the change in a maintenance window; ONLINE = ON for ALTER COLUMN requires SQL Server 2016+ and an " +
              "edition with the features of Enterprise.");

    // MC0005 — the documentation does not say which changes are free, so the classes come from the lock lab.
    public override bool AnalyzesColumnTypeChange => true;

    public override RewriteRisk ColumnTypeChangeRewrites(string? oldColumnType, string? newColumnType) =>
        SqlServerTypeChange.Rewrites(oldColumnType, newColumnType);

    public override string ColumnTypeChangeRisk(RewriteRisk rewrites) => rewrites == RewriteRisk.Certain
        ? $"This reads or rewrites the whole table under {SchemaLock}."
        : $"This change was not measured, so it may read or rewrite the whole table under {SchemaLock}.";

    public override string? ColumnTypeChangeSafeAlternative => AltersColumnsOnline
        ? $"Use ALTER TABLE ... ALTER COLUMN ... WITH (ONLINE = ON) (SQL Server 2016+) {OutsideOtherWork}." +
          RefusedForDependents + UnlessEnterprise("use a maintenance window") + $" Or, without ONLINE = ON: {NewColumnInBatches}."
        : $"{NewColumnInBatches}, or make the change in a maintenance window.";

    // Measured with the SQL generators of the provider 8 and 11 (DefaultColumnTypeTests). Text or binary without a length
    // is left out: in a key or an index it is shorter than max, and the operation does not say so. So is a
    // length that is too long, which means max except in an index. A length of -1 means max everywhere.
    public override string? DefaultColumnType(ColumnOperation column)
    {
        if (HasUnmodeledSetting(column))
            return null;

        Type type = column.ClrType;
        return type switch
        {
            _ when type == typeof(bool) => "bit",
            _ when type == typeof(byte) => "tinyint",
            _ when type == typeof(short) => "smallint",
            _ when type == typeof(int) => "int",
            _ when type == typeof(long) => "bigint",
            _ when type == typeof(float) => "real",
            _ when type == typeof(double) => "float",
            _ when type == typeof(decimal) => (column.Precision, column.Scale) switch
            {
                (null, null) => "decimal(18,2)",
                ({ } precision, { } scale) => $"decimal({precision},{scale})",
                _ => null,
            },
            _ when type == typeof(Guid) => "uniqueidentifier",
            _ when type == typeof(string) && column.MaxLength is { } length =>
                column.IsUnicode == false ? WithLength("varchar", length, 8000) : WithLength("nvarchar", length, 4000),
            _ when type == typeof(byte[]) && column.MaxLength is { } length => WithLength("varbinary", length, 8000),
            _ when type == typeof(DateTime) => "datetime2",
            _ when type == typeof(DateTimeOffset) => "datetimeoffset",
            _ when type == typeof(DateOnly) => "date",
            _ when type == typeof(TimeOnly) => "time",
            _ when type == typeof(TimeSpan) => "time",
            _ => null,
        };

        static string? WithLength(string name, int length, int longest) =>
            length < 0 ? $"{name}(max)"
            : length <= longest ? $"{name}({length})"
            : null;
    }

    // MC0006 — a new FK is validated against existing data (WITH CHECK is the default for new
    // constraints) while ALTER TABLE holds the Sch-M lock.
    public override bool AddForeignKeyValidatesUnderLock => true;

    public override string? AddForeignKeyRisk => ValidatesUnderLock;

    public override string? AddForeignKeySafeAlternative => ValidateLater;

    // MC0018 — silent: a nonclustered index is dropped under a short Sch-M lock, and SQL Server has no lighter way
    // (ONLINE is only for clustered indexes there).
    // https://learn.microsoft.com/sql/t-sql/statements/drop-index-transact-sql

    // MC0008 — SQL Server lock timeout is set in milliseconds.
    public override string? LockTimeoutRecommendation =>
        "Set a lock timeout early in the migration: migrationBuilder.Sql(\"SET LOCK_TIMEOUT 5000\") (milliseconds).";

    // MC0010 — see SqlServerOnlineStatement.
    internal override bool IsAdvisedOnlineStatement(string statement) =>
        (!HasNoOnlineOperations && SqlServerOnlineStatement.BuildsIndex(statement))
        || (AltersColumnsOnline && SqlServerOnlineStatement.AltersColumn(statement));

    // MC0011 — from SQL Server 2012 Enterprise, adding a NOT NULL column with a runtime-constant default changes only
    // metadata. Measured: without the features of Enterprise every such column rewrites the table.
    public override bool AnalyzesAddNotNullColumnWithDefault => true;

    private bool KeepsDefaultInMetadata => Version >= MetadataOnlyDefaultVersion && !HasNoOnlineOperations;

    public override RewriteRisk AddNotNullColumnWithDefaultRewrites(string? columnType, string? defaultValueSql) =>
        !KeepsDefaultInMetadata ? RewriteRisk.Certain
        : Edition == SqlServerEdition.Enterprise && SqlServerNewColumn.ChangesOnlyMetadata(columnType, defaultValueSql) ? RewriteRisk.None
        : RewriteRisk.Possible;

    public override Severity AddNotNullColumnWithDefaultSeverity => HasNoOnlineOperations ? Severity.Error : Severity.Warning;

    public override string? AddNotNullColumnWithDefaultSafeAlternative =>
        (!KeepsDefaultInMetadata
            ? "Add"
            : "On SQL Server 2012+ with the features of Enterprise edition, a constant default, or an expression evaluated once " +
              "such as GETUTCDATE(), changes only metadata, except for (max) types, xml and other types without a size limit" +
              (Edition is null ? "; set \"edition\" in the configuration to have it checked" : "") + ". Otherwise add") +
        " the column as nullable, backfill in batches, then add the NOT NULL constraint separately in a maintenance window: " +
        $"that last step reads every row under {SchemaLock} (see MC0004).";

    // MC0012 — same verified mechanism as MC0006: WITH CHECK validation of existing data under Sch-M.
    public override bool AddCheckConstraintValidatesUnderLock => true;

    public override string? AddCheckConstraintRisk => ValidatesUnderLock;

    public override string? AddCheckConstraintSafeAlternative => ValidateLater;

    public override string AddColumnRewriteRisk => $"This rewrites the entire table under {SchemaLock}.";

    // MC0013 — measured: PERSISTED rewrites the table, a column without it changes only metadata.
    public override bool AddStoredGeneratedColumnRewrites => true;

    public override string? AddStoredGeneratedColumnSafeAlternative =>
        "Add the computed column without PERSISTED (stored: false), which changes only metadata, or add a plain nullable " +
        "column and backfill it in batches.";

    // MC0014 — measured. The provider reads both annotations: SqlServer:Identity holds the seed and the increment.
    public override bool AddIdentityColumnRewrites => true;

    public override bool IsIdentityColumn(ColumnOperation operation) =>
        operation.FindAnnotation("SqlServer:Identity")?.Value is not null
        || Ops.HasIdentityStrategy(operation, "SqlServer:ValueGenerationStrategy");

    public override string? AddIdentityColumnSafeAlternative =>
        "Add a nullable column with DEFAULT NEXT VALUE FOR a sequence, backfill the existing rows in batches, then make it " +
        "NOT NULL as MC0004 advises: that last step reads every row. An existing column cannot become an identity; if it " +
        "has to be one, make the change in a maintenance window.";

    // MC0015 — measured: the unique index is built under Sch-M.
    public override bool AddUniqueConstraintLocksTable => true;

    public override string? AddUniqueConstraintRisk =>
        $"SQL Server builds the unique index behind it under {SchemaLock} until the build is done.";

    public override string? AddUniqueConstraintSafeAlternative => HasNoOnlineOperations
        ? "Add the constraint in a maintenance window: " + StandardHasNoOnline
        : $"Use ALTER TABLE ... ADD CONSTRAINT ... UNIQUE (...) WITH (ONLINE = ON) {OutsideOtherWork}." +
          UnlessEnterprise("add the constraint in a maintenance window");

    // MC0019 — measured: error 515, and SqlNullValueException when the old version reads the NULL.
    public override Severity InsertWithoutRequiredColumnSeverity => Severity.Error;

    public override Severity NullInRequiredColumnSeverity => Severity.Error;

    // EF Core drops the default constraint before every ALTER COLUMN.
    internal override bool AlterColumnCanKeepDefault => false;
}
