using System.Security.Cryptography;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;

namespace MigrationGuard.LockLab;

/// <summary>A throwaway database server. Its data disappears with the container.</summary>
internal static class LabContainer
{
    /// <summary>A new one for every run. The prefix has the kinds of characters SQL Server insists on.</summary>
    public static string Password { get; } = "Lab-" + RandomNumberGenerator.GetHexString(32);

    /// <param name="inMemory">A directory to keep in memory, or null for a server that cannot work like that.</param>
    public static async Task<IContainer> StartAsync(
        string image, int port, string? inMemory, IReadOnlyDictionary<string, string> environment, string[] command)
    {
        ContainerBuilder builder = new ContainerBuilder(image)
            .WithPortBinding(port, assignRandomHostPort: true)
            .WithEnvironment(environment)
            .WithCommand(command);
        IContainer container = (inMemory is null ? builder : builder.WithTmpfsMount(inMemory)).Build();
        await container.StartAsync();
        return container;
    }

    /// <summary>Waits for a login instead of a log line: the images start the server twice.</summary>
    public static async Task WaitForAsync(Func<Task> connect)
    {
        for (int attempt = 0; ; attempt++)
        {
            try
            {
                await connect();
                return;
            }
            catch (System.Data.Common.DbException) when (attempt < 120)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(500));
            }
        }
    }
}
