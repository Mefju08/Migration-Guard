namespace MigrationGuard.Core;

/// <summary>
/// PostgreSQL provider profile. <paramref name="version"/> is the major version (e.g. 16); it is
/// stored for version-dependent rules added in later phases.
/// </summary>
public sealed class PostgreSqlProfile : ProviderProfile
{
    public PostgreSqlProfile(int version) => Version = version;

    public int Version { get; }

    public override string DisplayName => "PostgreSQL";

    public override string ActiveProvider => "Npgsql.EntityFrameworkCore.PostgreSQL";

    // A plain CREATE INDEX takes a SHARE lock that blocks writes for the whole build.
    // https://www.postgresql.org/docs/current/sql-createindex.html
    public override bool IndexCreationBlocksWrites => true;

    public override string? ConcurrentIndexSafeAlternative =>
        "Build the index without holding a write lock: migrationBuilder.Sql(\"CREATE INDEX CONCURRENTLY ...\", " +
        "suppressTransaction: true). CONCURRENTLY cannot run inside a transaction.";
}
