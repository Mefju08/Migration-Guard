namespace MigrationGuard.Core;

/// <summary>
/// A parsed <c>[SafeToRun]</c> annotation: rule id + the recorded justification.
/// </summary>
public sealed record SafeToRunSuppression(string RuleId, string Reason)
{
    /// <summary>False for an empty or whitespace-only reason, which suppresses nothing.</summary>
    internal bool HasReason => !string.IsNullOrWhiteSpace(Reason);
}
