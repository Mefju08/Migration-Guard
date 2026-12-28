namespace MigrationGuard.Tool.Tests;

internal static class ToolDirectory
{
    /// <summary>Deletes a directory that the tool loaded an assembly from in this process, as far as Windows lets it go.</summary>
    public static void Delete(string path)
    {
        try
        {
            Directory.Delete(path, recursive: true);
        }
        catch (UnauthorizedAccessException)
        {
            // The load context of the tool keeps the assemblies mapped until the process ends.
        }
        catch (IOException)
        {
            // The .NET host reads deps.json through a handle that child processes inherit. When another test starts one at that
            // moment, the file stays open until the child ends.
        }
    }
}
