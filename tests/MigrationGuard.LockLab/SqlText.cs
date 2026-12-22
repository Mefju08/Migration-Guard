namespace MigrationGuard.LockLab;

internal static class SqlText
{
    /// <summary>The form in which the evidence files keep a statement.</summary>
    public static string OneLine(string sql) =>
        string.Join(' ', sql.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).TrimEnd(';', ' ');
}
