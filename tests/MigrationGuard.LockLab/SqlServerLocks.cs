namespace MigrationGuard.LockLab;

/// <summary>Lock modes as <c>sys.dm_tran_locks</c> names them.</summary>
internal static class SqlServerLocks
{
    private static readonly string[] ByStrength =
        ["Sch-S", "IS", "IU", "IX", "S", "SIU", "SIX", "UIX", "U", "BU", "X", "Sch-M"];

    /// <summary>Null when there is none.</summary>
    public static string? Strongest(IEnumerable<string> modes) => modes.MaxBy(mode => Array.IndexOf(ByStrength, mode));
}
