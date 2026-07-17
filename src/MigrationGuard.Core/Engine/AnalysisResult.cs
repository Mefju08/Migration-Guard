namespace MigrationGuard.Core;

/// <summary>Outcome of an analysis run: the diagnostics plus convenience roll-ups.</summary>
public sealed class AnalysisResult
{
    public AnalysisResult(IReadOnlyList<Diagnostic> diagnostics)
        : this(diagnostics, Array.Empty<SuppressedDiagnostic>(), analyzedMigrationCount: 0, baselinedMigrationCount: 0, Array.Empty<string>())
    {
    }

    public AnalysisResult(
        IReadOnlyList<Diagnostic> diagnostics,
        IReadOnlyList<SuppressedDiagnostic> suppressed,
        int analyzedMigrationCount,
        int baselinedMigrationCount,
        IReadOnlyList<string> notes)
    {
        Diagnostics = diagnostics ?? throw new ArgumentNullException(nameof(diagnostics));
        Suppressed = suppressed ?? throw new ArgumentNullException(nameof(suppressed));
        AnalyzedMigrationCount = analyzedMigrationCount;
        BaselinedMigrationCount = baselinedMigrationCount;
        Notes = notes ?? throw new ArgumentNullException(nameof(notes));
    }

    public IReadOnlyList<Diagnostic> Diagnostics { get; }

    /// <summary>
    /// Findings acknowledged via <c>[SafeToRun]</c> — excluded from <see cref="Diagnostics"/> but kept
    /// visible (with the recorded reason) so suppressions stay auditable instead of vanishing.
    /// </summary>
    public IReadOnlyList<SuppressedDiagnostic> Suppressed { get; }

    /// <summary>Number of migrations analyzed (baselined ones excluded). 0 when unknown (hand-built results).</summary>
    public int AnalyzedMigrationCount { get; }

    /// <summary>Number of migrations skipped entirely because they are listed in the baseline.</summary>
    public int BaselinedMigrationCount { get; }

    /// <summary>Configuration-level remarks (e.g. "provider not configured") rendered by the reports.</summary>
    public IReadOnlyList<string> Notes { get; }

    public bool HasErrors => Diagnostics.Any(d => d.Severity == Severity.Error);

    public int Count(Severity severity) => Diagnostics.Count(d => d.Severity == severity);
}

/// <summary>A finding that a <c>[SafeToRun]</c> annotation acknowledged, with the recorded reason.</summary>
public sealed record SuppressedDiagnostic(Diagnostic Diagnostic, string Reason);
