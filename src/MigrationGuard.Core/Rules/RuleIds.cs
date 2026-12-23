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
    public const string MC0007 = "MC0007"; // data change (UPDATE/DELETE) in a migration
    public const string MC0008 = "MC0008"; // no lock_timeout on a large table
    public const string MC0009 = "MC0009"; // Down destroys data backfilled by Up
    public const string MC0010 = "MC0010"; // raw SqlOperation (not analyzable)
    public const string MC0011 = "MC0011"; // AddColumn NOT NULL + default on a large table
    public const string MC0012 = "MC0012"; // AddCheckConstraint (validation under lock)
    public const string MC0013 = "MC0013"; // AddColumn stored generated (rewrite)
    public const string MC0014 = "MC0014"; // AddColumn identity / auto-increment (rewrite)
    public const string MC0015 = "MC0015"; // AddUniqueConstraint (ACCESS EXCLUSIVE)
    public const string MC0016 = "MC0016"; // AddColumn json (prefer jsonb)
    public const string MC0017 = "MC0017"; // non-unique index over many columns
    public const string MC0018 = "MC0018"; // DropIndex (ACCESS EXCLUSIVE)
    public const string MC0019 = "MC0019"; // required column left the model, but not the database

    /// <summary>Every built-in rule id — used to reject typo'd ids in severity overrides so a
    /// misspelled "MC017" fails loudly instead of silently doing nothing.</summary>
    public static readonly IReadOnlySet<string> All = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        MC0001, MC0002, MC0003, MC0004, MC0005, MC0006, MC0007, MC0008, MC0009,
        MC0010, MC0011, MC0012, MC0013, MC0014, MC0015, MC0016, MC0017, MC0018,
        MC0019,
    };
}
