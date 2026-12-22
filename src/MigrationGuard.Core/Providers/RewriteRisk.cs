namespace MigrationGuard.Core;

/// <summary>Whether the database rewrites the whole table for an operation.</summary>
public enum RewriteRisk
{
    /// <summary>It does not.</summary>
    None,

    /// <summary>It depends on something the migration does not say, or the operation is not one we know.</summary>
    Possible,

    /// <summary>It does.</summary>
    Certain,
}
