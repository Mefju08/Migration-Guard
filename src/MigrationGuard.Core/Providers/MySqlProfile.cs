using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace MigrationGuard.Core;

/// <summary>
/// MySQL provider profile. Behaviors are sourced from the MySQL 8.4 "InnoDB Online DDL Operations"
/// reference (see docs/rules/*.md), which tabulates per operation whether it rebuilds the table and
/// whether it permits concurrent DML. MySQL is unusually online: creating or dropping an index and
/// adding a column are metadata-only, so several rules that fire on PostgreSQL stay silent here.
/// MariaDB is intentionally NOT covered by this profile — its online-DDL history differs and is not
/// verified. The version is the major one (8 = MySQL 8.0+).
/// </summary>
public sealed class MySqlProfile : ProviderProfile
{
    private const string PomeloProvider = "Pomelo.EntityFrameworkCore.MySql";
    private const string OracleProvider = "MySql.EntityFrameworkCore";

    /// <summary>The EF Core providers for MySQL. Microting continues Pomelo; before 10.0.6 it also has Pomelo's name.</summary>
    internal static IReadOnlyList<string> KnownProviders { get; } =
        [PomeloProvider, "Microting.EntityFrameworkCore.MySql", OracleProvider];

    /// <summary>MySQL 8.0 made ADD COLUMN an INSTANT, metadata-only operation (INSTANT from 8.0.12).</summary>
    private const int InstantAddColumnVersion = 8;

    /// <summary>MySQL enforces CHECK constraints from 8.0.16; before, it parsed and ignored them. The profile knows
    /// only the major version.</summary>
    private const int EnforcedCheckVersion = 8;

    /// <param name="version">Major version of the server.</param>
    /// <param name="activeProvider">Name of the EF Core provider the migrations run with. It counts only when the
    /// migrations assembly does not reference exactly one provider for MySQL; otherwise that one's name is used.</param>
    public MySqlProfile(int version, string activeProvider = PomeloProvider) =>
        (Version, ActiveProvider) = (version, activeProvider);

    public int Version { get; }

    public override string DisplayName => "MySQL";

    public override string ActiveProvider { get; }

    // "Statements That Cause an Implicit Commit": https://dev.mysql.com/doc/refman/8.4/en/implicit-commit.html
    internal override bool CommitsEverySchemaChange => true;

    // Intentionally silent (conservative defaults kept), each for a verified reason:
    //   MC0003 — "The table remains available for read and write operations while the index is being
    //     created." Secondary index creation is in-place and permits concurrent DML.
    //   MC0018 — dropping an index is in-place, metadata-only, concurrent DML permitted.
    //   MC0015 — a unique index is a secondary index (concurrent DML permitted); the online-DDL page
    //     has no dedicated "unique index" row, so no distinct locking fact is claimed.
    //   MC0016 — MySQL has a single json type, with no jsonb analogue to prefer.

    // MC0004 — "Rebuilds the table in place. ... Data is reorganized substantially, making it an
    // expensive operation" but "Permits Concurrent DML: Yes". Warning, not Error.
    public override bool AnalyzesSetNotNull => true;

    public override Severity SetNotNullSeverity => Severity.Warning;

    public override string? SetNotNullRisk =>
        "On MySQL this rebuilds the table in place — data is reorganized substantially, making it an " +
        "expensive operation on large tables — though reads and writes continue during the rebuild.";

    // Measured: one MODIFY COLUMN does both changes, and a new type accepts only ALGORITHM=COPY.
    public override string? SetNotNullRiskWith(RewriteRisk typeChange) => typeChange switch
    {
        RewriteRisk.None => SetNotNullRisk,
        RewriteRisk.Certain =>
            "The same statement changes the type of the column, so MySQL copies the table, and writes wait until the copy is done.",
        _ =>
            "On MySQL this rebuilds the table, which is expensive on large tables. Reads and writes continue, unless the type of " +
            "the column changes, too: then MySQL copies the table, and writes wait until the copy is done.",
    };

    public override string? SetNotNullSafeAlternative =>
        "Backfill any NULLs first, then apply the change in a low-traffic window, because rebuilding a large table is " +
        "expensive. Keep a change of the type in a migration of its own (see MC0005): it copies the table and blocks writes.";

    // MC0005 — "Changing the column data type ... is only supported with ALGORITHM=COPY" and does not
    // permit concurrent DML. Error. The one documented no-rewrite change is a VARCHAR size increase that
    // stays within the same length-byte class (see ColumnTypeChangeRewrites).
    public override bool AnalyzesColumnTypeChange => true;

    public override string? ColumnTypeChangeSafeAlternative =>
        "A type change is only supported with ALGORITHM=COPY, which rebuilds the table and blocks " +
        "concurrent writes. Add a new column of the target type, backfill in batches, switch " +
        "reads/writes, then drop the old column across separate releases.";

    // Measured with the SQL generators of Pomelo 8, Oracle 8 and Microting 11 (DefaultColumnTypeTests); what they
    // disagree on is left out. So is a text or binary column without a length: a key or an index makes it shorter, and
    // the operation does not say so. A text of 4000 characters is still a varchar, one of 20,000 is not.
    public override string? DefaultColumnType(ColumnOperation column)
    {
        if (HasUnmodeledSetting(column) || column.MaxLength > 4000)
            return null;

        Type type = column.ClrType;
        return type switch
        {
            _ when type == typeof(bool) => "tinyint(1)",
            _ when type == typeof(short) => "smallint",
            _ when type == typeof(int) => "int",
            _ when type == typeof(long) => "bigint",
            _ when type == typeof(float) => "float",
            _ when type == typeof(double) => "double",
            _ when type == typeof(decimal) && column is { Precision: { } precision, Scale: { } scale } => $"decimal({precision},{scale})",
            _ when type == typeof(Guid) => "char(36)",
            _ when type == typeof(string) && LengthLimit(column) is { } length => $"varchar({length})",
            _ when type == typeof(byte[]) && LengthLimit(column) is { } length => $"varbinary({length})",
            _ when type == typeof(DateTime) => "datetime(6)",
            _ when type == typeof(DateOnly) => "date",
            _ when type == typeof(TimeSpan) => "time(6)",
            _ => null,
        };
    }

    // The docs speak in BYTES ("in-place ALTER TABLE only supports increasing VARCHAR column size from
    // 0 to 255 bytes, or from 256 bytes to a greater size"); EF gives us CHARACTERS and the charset
    // (1-4 bytes/char for utf8mb4) is unknown. A widening is therefore safe only when it stays in the
    // same length-byte class under every possible charset multiplier.
    public override RewriteRisk ColumnTypeChangeRewrites(string? oldColumnType, string? newColumnType)
    {
        MySqlColumnType? oldType = MySqlColumnType.TryParse(oldColumnType);
        MySqlColumnType? newType = MySqlColumnType.TryParse(newColumnType);
        if (oldType is null || newType is null)
            return RewriteRisk.Certain;

        // Two names of one type, such as int and integer.
        if (oldType.BaseName == newType.BaseName && oldType.Modifiers.SequenceEqual(newType.Modifiers))
            return RewriteRisk.None;

        if (oldType.BaseName != "varchar" || newType.BaseName != "varchar")
            return RewriteRisk.Certain;
        if (oldType.Modifiers.Count != 1 || newType.Modifiers.Count != 1)
            return RewriteRisk.Certain;

        int oldChars = oldType.Modifiers[0];
        int newChars = newType.Modifiers[0];
        if (newChars < oldChars)
            return RewriteRisk.Certain;   // "Decreasing VARCHAR size ... requires a table copy."

        for (int bytesPerChar = 1; bytesPerChar <= 4; bytesPerChar++)
        {
            bool oldFitsOneLengthByte = oldChars * bytesPerChar <= 255;
            bool newFitsOneLengthByte = newChars * bytesPerChar <= 255;
            if (oldFitsOneLengthByte != newFitsOneLengthByte)
                return RewriteRisk.Certain;   // crosses the 1-byte/2-byte length-prefix boundary under some charset
        }

        return RewriteRisk.None;
    }

    // MC0006 — "The INPLACE algorithm is supported when foreign_key_checks is disabled. Otherwise, only
    // the COPY algorithm is supported." EF migrations run with foreign_key_checks enabled, so the FK is
    // added with ALGORITHM=COPY, which rebuilds the table and blocks concurrent DML. Error.
    public override bool AddForeignKeyValidatesUnderLock => true;

    public override string? AddForeignKeyRisk =>
        "With foreign_key_checks enabled (the EF default) MySQL adds the constraint with ALGORITHM=COPY, " +
        "rebuilding the table and blocking concurrent writes.";

    public override string? AddForeignKeySafeAlternative =>
        "EF migrations run with foreign_key_checks enabled, so MySQL adds the constraint with " +
        "ALGORITHM=COPY — the table is rebuilt and concurrent writes are blocked. Add it in a " +
        "low-traffic window, and make sure the referencing data is already consistent.";

    // MC0008 — MySQL's lock wait timeout is a session variable, in seconds.
    public override string? LockTimeoutRecommendation =>
        "Set a lock wait timeout early in the migration: migrationBuilder.Sql(\"SET SESSION lock_wait_timeout = 5\") (seconds).";

    // MC0011 — from MySQL 8.0, ADD COLUMN is INSTANT/in-place and metadata-only, so a NOT NULL column
    // with a default does not rewrite -> no rewrite verdict, the rule stays silent. Below 8 the behavior
    // is not verified here, so it is not analyzed at all.
    public override bool AnalyzesAddNotNullColumnWithDefault => Version >= InstantAddColumnVersion;

    public override RewriteRisk AddNotNullColumnWithDefaultRewrites(string? columnType, string? defaultValueSql) =>
        RewriteRisk.None;

    // MC0012 — not on the online-DDL page. Measured on 8.4 and 9.7: only ALGORITHM=COPY with LOCK=SHARED is accepted,
    // for a new constraint and for switching NOT ENFORCED to ENFORCED (docs/evidence/lock-matrix.md). Error.
    public override bool AddCheckConstraintValidatesUnderLock => Version >= EnforcedCheckVersion;

    public override string? AddCheckConstraintRisk =>
        "MySQL copies the table to check the existing rows, and writes wait until the copy is done. A row that breaks the " +
        "condition ends it with error 3819.";

    public override string? AddCheckConstraintSafeAlternative =>
        "Add the constraint in a low-traffic window. NOT ENFORCED only moves the cost: adding it that way is " +
        "instant, but switching it to ENFORCED copies the table and blocks writes, too.";

    // MC0013 — "ADD COLUMN is not an in-place operation for stored columns ... the table is rebuilt"
    // and concurrent DML is not permitted. Error. A VIRTUAL generated column is instant and is not
    // flagged (the rule only fires on IsStored). Oracle's provider leaves the word STORED out of the statement, so with
    // it every generated column is virtual (measured, docs/evidence/lock-matrix.md).
    public override bool AddStoredGeneratedColumnRewrites => ActiveProvider != OracleProvider;

    public override string? AddStoredGeneratedColumnSafeAlternative =>
        "Adding a STORED generated column rebuilds the table and blocks concurrent writes. Use a VIRTUAL " +
        "generated column (computed on read, no rewrite) or add a plain column and backfill it in batches.";

    // MC0014 — "Concurrent DML is not permitted when adding an auto-increment column. Data is
    // reorganized substantially, making it an expensive operation." Error.
    public override bool AddIdentityColumnRewrites => true;

    // Annotation names are case-sensitive: the first is from Pomelo and Microting, the second from Oracle's provider.
    // The latter leaves AUTO_INCREMENT out when the column also has a default, and `migrations add` writes one for
    // every column of an existing table (measured). What is left is a plain column.
    public override bool IsIdentityColumn(ColumnOperation operation) =>
        Ops.HasIdentityStrategy(operation, "MySql:ValueGenerationStrategy")
        || (operation is { DefaultValue: null, DefaultValueSql: null }
            && Ops.HasIdentityStrategy(operation, "MySQL:ValueGenerationStrategy"));

    public override string? AddIdentityColumnSafeAlternative =>
        "Adding an AUTO_INCREMENT column blocks concurrent writes and rebuilds the table. A plain column that is " +
        "backfilled first only moves the cost: making it AUTO_INCREMENT later copies the table and blocks writes, " +
        "too. Run that step in a low-traffic window.";

    // MC0019 — measured: error 1364 in strict mode only, so the severity stays a Warning; InvalidCastException when the old
    // version reads the NULL.
    public override string InsertWithoutRequiredColumnEffect =>
        "Every INSERT of the new version into the table fails, unless the server runs without strict mode.";

    public override Severity NullInRequiredColumnSeverity => Severity.Error;

    // Also in strict mode: the first value of the type.
    internal override bool HasImplicitDefault(string? columnType) =>
        columnType?.TrimStart().StartsWith("enum", StringComparison.OrdinalIgnoreCase) == true;

    // EF Core writes MODIFY COLUMN, which replaces the whole definition.
    internal override bool AlterColumnCanKeepDefault => false;
}
