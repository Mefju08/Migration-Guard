namespace MigrationGuard.Core;

/// <summary>Stable rule identifiers. Extended as rules are implemented across phases.</summary>
public static class RuleIds
{
    public const string MC0001 = "MC0001"; // DropColumn / DropTable
    public const string MC0002 = "MC0002"; // RenameColumn / RenameTable
    public const string MC0003 = "MC0003"; // CreateIndex (blocking)
}
