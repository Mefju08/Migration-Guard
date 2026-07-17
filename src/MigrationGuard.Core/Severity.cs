namespace MigrationGuard.Core;

/// <summary>
/// Diagnostic severity. Ordered so that higher values are more severe. Only <see cref="Error"/>
/// fails a build (CLI exit code 1); <see cref="Warning"/> and <see cref="Info"/> are reported but
/// do not fail. <see cref="None"/> disables a rule entirely — the engine never emits a diagnostic at
/// this severity (mirrors <c>severity = none</c> in .editorconfig).
/// </summary>
public enum Severity
{
    /// <summary>Rule is disabled: nothing is reported.</summary>
    None = 0,
    Info = 1,
    Warning = 2,
    Error = 3,
}
