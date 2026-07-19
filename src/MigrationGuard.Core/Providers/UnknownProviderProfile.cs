namespace MigrationGuard.Core;

/// <summary>
/// Fallback profile for providers MigrationGuard does not model. Inherits every conservative default
/// from <see cref="ProviderProfile"/>, so only provider-agnostic rules (MC0001, MC0002, MC0007,
/// MC0009, MC0010 and MC0017) fire; provider-specific rules stay silent rather than inventing facts
/// (SPEC §6).
/// </summary>
public sealed class UnknownProviderProfile : ProviderProfile
{
    private readonly string _activeProvider;

    public UnknownProviderProfile(string? activeProvider = null) => _activeProvider = activeProvider ?? string.Empty;

    public override string DisplayName => "unknown provider";

    public override string ActiveProvider => _activeProvider;
}
