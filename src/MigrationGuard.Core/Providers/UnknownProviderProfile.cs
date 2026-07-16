namespace MigrationGuard.Core;

/// <summary>
/// Fallback profile for providers MigrationGuard does not model. Every provider-specific capability
/// answers conservatively so that only provider-agnostic rules (MC0001, MC0002, ...) fire; rules
/// keyed on provider behavior stay silent rather than inventing facts (SPEC §6, rule facts policy).
/// </summary>
public sealed class UnknownProviderProfile : ProviderProfile
{
    private readonly string _activeProvider;

    public UnknownProviderProfile(string? activeProvider = null) => _activeProvider = activeProvider ?? string.Empty;

    public override string DisplayName => "unknown provider";

    public override string ActiveProvider => _activeProvider;

    public override bool IndexCreationBlocksWrites => false;

    public override string? ConcurrentIndexSafeAlternative => null;
}
