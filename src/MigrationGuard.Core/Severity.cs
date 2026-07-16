namespace MigrationGuard.Core;

/// <summary>
/// Diagnostic severity. Ordered so that higher values are more severe. Only <see cref="Error"/>
/// fails a build (CLI exit code 1); <see cref="Warning"/> and <see cref="Info"/> are reported but
/// do not fail.
/// </summary>
public enum Severity
{
    Info = 0,
    Warning = 1,
    Error = 2,
}
