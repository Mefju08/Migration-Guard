namespace MigrationGuard.LockLab;

/// <summary>A server the lab starts: a supported version and, where the vendor sells several, the edition.</summary>
public sealed record LabServer(string Version, string? Edition = null)
{
    public int Major => int.Parse(Version.Split('.')[0]);

    /// <summary>The name on the command line and in file names, e.g. <c>18</c> or <c>2022-standard</c>.</summary>
    public override string ToString() => Edition is null ? Version : $"{Version}-{Edition}";
}
