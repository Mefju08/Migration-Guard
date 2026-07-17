using System.Reflection;
using MigrationGuard.Annotations;

namespace MigrationGuard.Core;

/// <summary>
/// Reads <see cref="SafeToRunAttribute"/> annotations off a migration type into
/// <see cref="SafeToRunSuppression"/> records.
/// </summary>
internal static class SafeToRunReader
{
    public static IReadOnlyList<SafeToRunSuppression> Read(Type migrationType)
    {
        ArgumentNullException.ThrowIfNull(migrationType);

        return migrationType
            .GetCustomAttributes<SafeToRunAttribute>(inherit: false)
            .Select(a => new SafeToRunSuppression(a.RuleId, a.Reason))
            .ToArray();
    }
}
