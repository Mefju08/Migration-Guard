namespace MigrationGuard.Tool;

/// <summary>Parsed CLI inputs for one analysis run.</summary>
internal sealed class RunOptions
{
    public required string? AssemblyPath { get; init; }
    public required string? ContextName { get; init; }
    public string? ConfigPath { get; init; }
    public string Format { get; init; } = "text";
    public bool UseColor { get; init; }
}
