namespace MigrationGuard.Core;

/// <summary>
/// SQL Server provider profile. Conservative on purpose (rule facts policy): only behaviors verified
/// against Microsoft documentation are modeled. PostgreSQL-specific mitigations (NOT VALID checks/FKs)
/// are intentionally NOT reused for SQL Server. See docs/rules/*.md for citations and TODOs.
/// </summary>
public sealed class SqlServerProfile : ProviderProfile
{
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
        "Create the index WITH (ONLINE = ON) to avoid long-term table locks. Online index operations are " +
        "not available in every SQL Server edition (typically Enterprise) — confirm for your edition.";

    // MC0008 — SQL Server lock timeout is set in milliseconds.
    public override string? LockTimeoutRecommendation =>
        "Set a lock timeout early in the migration: migrationBuilder.Sql(\"SET LOCK_TIMEOUT 5000\") (milliseconds).";

    // MC0011 — flagged conservatively. Whether adding a NOT NULL column with a default is metadata-only
    // is edition/version-dependent on SQL Server and is NOT verified here, so we never claim it is safe.
    public override bool AnalyzesAddNotNullColumnWithDefault => true;

    public override bool AddNotNullColumnWithDefaultRewrites(bool defaultIsConstant) => true;

    public override string? AddNotNullColumnWithDefaultSafeAlternative =>
        "Add the column as nullable, backfill in batches, then add the NOT NULL constraint separately. " +
        "Whether SQL Server performs this as a metadata-only operation is edition/version-dependent — verify.";
}
