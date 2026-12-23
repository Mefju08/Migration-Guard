using MigrationGuard.Core;

namespace MigrationGuard.Testing;

/// <summary>
/// Thrown by <see cref="MigrationCheck"/> when a migration violates a rule at Error severity, or when a finding is a Warning
/// because of an unconfirmed comparison with the release (<see cref="ReleaseVerdict.Unconfirmed"/>). The
/// message is the full formatted report; <see cref="Diagnostics"/> exposes the structured findings.
/// </summary>
public sealed class MigrationGuardException : Exception
{
    public MigrationGuardException(IReadOnlyList<Diagnostic> diagnostics, string report)
        : base(report) =>
        Diagnostics = diagnostics ?? throw new ArgumentNullException(nameof(diagnostics));

    public IReadOnlyList<Diagnostic> Diagnostics { get; }
}
