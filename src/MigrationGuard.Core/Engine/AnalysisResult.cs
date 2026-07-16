namespace MigrationGuard.Core;

/// <summary>Outcome of an analysis run: the diagnostics plus convenience roll-ups.</summary>
public sealed class AnalysisResult
{
    public AnalysisResult(IReadOnlyList<Diagnostic> diagnostics) =>
        Diagnostics = diagnostics ?? throw new ArgumentNullException(nameof(diagnostics));

    public IReadOnlyList<Diagnostic> Diagnostics { get; }

    public bool HasErrors => Diagnostics.Any(d => d.Severity == Severity.Error);

    public int Count(Severity severity) => Diagnostics.Count(d => d.Severity == severity);
}
