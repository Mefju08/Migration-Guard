using System.Reflection;

namespace MigrationGuard.LockLab;

internal static class PackageVersion
{
    public static string Of(Assembly assembly) =>
        assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion.Split('+')[0];
}
