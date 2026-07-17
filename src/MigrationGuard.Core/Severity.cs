namespace MigrationGuard.Core;

/// <summary>
/// Diagnostic severity. Ordered so that higher values are more severe. Only <see cref="Error"/>
/// fails a build (CLI exit code 1); <see cref="Warning"/> and <see cref="Info"/> are reported but
/// do not fail. <see cref="None"/> disables a rule entirely — the engine never emits a diagnostic at
/// this severity (mirrors <c>severity = none</c> in .editorconfig).
/// </summary>
/// <remarks>
/// <see cref="None"/> is deliberately -1 rather than 0: enum constants are baked into consumers' IL,
/// so renumbering Info/Warning/Error would silently change the meaning of already-compiled calls.
/// </remarks>
public enum Severity
{
    /// <summary>Rule is disabled: nothing is reported.</summary>
    None = -1,
    Info = 0,
    Warning = 1,
    Error = 2,
}
