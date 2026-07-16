namespace MigrationGuard.Core;

/// <summary>Stable rule identifiers.</summary>
public static class RuleIds
{
    public const string MC0001 = "MC0001"; // DropColumn / DropTable
    public const string MC0002 = "MC0002"; // RenameColumn / RenameTable
    public const string MC0003 = "MC0003"; // CreateIndex (blocking)
    public const string MC0004 = "MC0004"; // AlterColumn -> SET NOT NULL
    public const string MC0005 = "MC0005"; // AlterColumn -> type change (rewrite)
    public const string MC0006 = "MC0006"; // AddForeignKey (validation under lock)
    public const string MC0007 = "MC0007"; // data change mixed with schema change
    public const string MC0008 = "MC0008"; // no lock_timeout on a large table
    public const string MC0009 = "MC0009"; // Down destroys data backfilled by Up
    public const string MC0010 = "MC0010"; // raw SqlOperation (not analyzable)
    public const string MC0011 = "MC0011"; // AddColumn NOT NULL + default on a large table
}
