namespace MigrationGuard.Core;

/// <summary>
/// Provider-specific knowledge that rules consult so their advice matches the target database.
/// Members are added only as rules need them (SPEC §6). Unknown providers use conservative values
/// (see <see cref="UnknownProviderProfile"/>) so that provider-specific rules stay silent rather
/// than guessing.
/// </summary>
public abstract class ProviderProfile
{
    /// <summary>Short provider name for messages, e.g. <c>"PostgreSQL"</c>.</summary>
    public abstract string DisplayName { get; }

    /// <summary>
    /// The EF Core <c>Migration.ActiveProvider</c> string, e.g.
    /// <c>"Npgsql.EntityFrameworkCore.PostgreSQL"</c>. Used to build the operation model.
    /// </summary>
    public abstract string ActiveProvider { get; }

    /// <summary>
    /// Whether a plain <c>CREATE INDEX</c> blocks writes on the table for the build's duration
    /// (drives MC0003). Conservative default for unknown providers is <c>false</c>.
    /// </summary>
    public abstract bool IndexCreationBlocksWrites { get; }

    /// <summary>Provider-specific safe alternative text for MC0003, or null if not applicable.</summary>
    public abstract string? ConcurrentIndexSafeAlternative { get; }
}
