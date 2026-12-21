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
        IReadOnlyList<string> notes,
        int operationCount = 0,
        int unanalyzedSqlCount = 0)
    {
        Diagnostics = diagnostics ?? throw new ArgumentNullException(nameof(diagnostics));
        Suppressed = suppressed ?? throw new ArgumentNullException(nameof(suppressed));
        AnalyzedMigrationCount = analyzedMigrationCount;
        BaselinedMigrationCount = baselinedMigrationCount;
        Notes = notes ?? throw new ArgumentNullException(nameof(notes));
        OperationCount = operationCount;
        UnanalyzedSqlCount = unanalyzedSqlCount;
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

    /// <summary>
    /// Number of <c>Up</c> operations in the analyzed migrations (baselined ones excluded). 0 when unknown
    /// (hand-built results).
    /// </summary>
    public int OperationCount { get; }

    /// <summary>
    /// How many of <see cref="OperationCount"/> are raw SQL the rules cannot analyze. Counted by the engine
    /// with the definition MC0010 uses, but regardless of whether that rule is disabled or acknowledged.
    /// </summary>
    public int UnanalyzedSqlCount { get; }

    /// <summary>Configuration-level remarks (e.g. "provider not configured") rendered by the reports.</summary>
    public IReadOnlyList<string> Notes { get; }

    public bool HasErrors => Diagnostics.Any(d => d.Severity == Severity.Error);

    public int Count(Severity severity) => Diagnostics.Count(d => d.Severity == severity);
}

/// <summary>A finding that a <c>[SafeToRun]</c> annotation acknowledged, with the recorded reason.</summary>
public sealed record SuppressedDiagnostic(Diagnostic Diagnostic, string Reason);
