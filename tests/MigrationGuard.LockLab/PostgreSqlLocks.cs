namespace MigrationGuard.LockLab;

/// <summary>Lock modes as <c>pg_locks</c> names them.</summary>
internal static class PostgreSqlLocks
{
    private static readonly string[] ByStrength =
    [
        "AccessShareLock", "RowShareLock", "RowExclusiveLock", "ShareUpdateExclusiveLock",
        "ShareLock", "ShareRowExclusiveLock", "ExclusiveLock", "AccessExclusiveLock",
    ];

    /// <summary>The strongest of them as in the documentation: <c>ShareRowExclusiveLock</c> is
    /// <c>SHARE ROW EXCLUSIVE</c>. Null when there is none.</summary>
    public static string? Strongest(IEnumerable<string> modes)
    {
        string? strongest = modes.MaxBy(mode => Array.IndexOf(ByStrength, mode));
        return strongest is null
            ? null
            : string.Concat(strongest[..^"Lock".Length].Select((c, i) => i > 0 && char.IsUpper(c) ? $" {c}" : $"{c}")).ToUpperInvariant();
    }
}
