using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;

namespace MigrationGuard.LockLab;

/// <summary>A throwaway database server. Everything lives in memory and disappears with the container.</summary>
internal static class LabContainer
{
    /// <summary>A password for a server that only this process can reach, for as long as the lab runs.</summary>
    public const string Password = "lab";

    public static async Task<IContainer> StartAsync(
        string image, int port, string dataDirectory, IReadOnlyDictionary<string, string> environment, string[] command)
    {
        IContainer container = new ContainerBuilder(image)
            .WithPortBinding(port, assignRandomHostPort: true)
            .WithTmpfsMount(dataDirectory)
            .WithEnvironment(environment)
            .WithCommand(command)
            .Build();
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
