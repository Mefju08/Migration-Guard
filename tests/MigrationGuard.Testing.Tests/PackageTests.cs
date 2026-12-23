using System.Diagnostics;
using System.IO.Compression;
using System.Xml.Linq;
using MigrationGuard.Tool.Tests;

namespace MigrationGuard.Testing.Tests;

public class PackageTests
{
    [Fact]
    public async Task TestingPackage_DependsOnExactlyItsOwnVersionOfCore()
    {
        // It uses internal types of Core (Release/), which another version can have changed.
        string configuration = Directory.GetParent(Path.GetDirectoryName(typeof(PackageTests).Assembly.Location)!)!.Name;
        string project = Path.Combine(TempGitRepository.TestsDirectory(), "..", "src", "MigrationGuard.Testing");
        string output = Directory.CreateTempSubdirectory("mg-").FullName;
        try
        {
            // A build node that stays for the next build would keep the output open.
            using Process pack = Process.Start(new ProcessStartInfo(
                "dotnet", ["pack", project, "--configuration", configuration, "--no-build", "--output", output, "-nodeReuse:false"])
            {
                RedirectStandardOutput = true,
            })!;
            using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
            try
            {
                string log = await pack.StandardOutput.ReadToEndAsync(timeout.Token);
                await pack.WaitForExitAsync(timeout.Token);
                Assert.True(pack.ExitCode == 0, log);
            }
            catch (OperationCanceledException)
            {
                pack.Kill(entireProcessTree: true);
                throw;
            }

            using ZipArchive package = ZipFile.OpenRead(Assert.Single(Directory.GetFiles(output, "*.nupkg")));
            using Stream nuspec = package.Entries.Single(entry => entry.Name.EndsWith(".nuspec", StringComparison.Ordinal)).Open();
            XElement[] elements = [.. XDocument.Load(nuspec).Descendants()];
            string version = elements.Single(element => element.Name.LocalName == "version").Value;
            XElement core = elements.Single(element =>
                element.Name.LocalName == "dependency" && (string?)element.Attribute("id") == "MigrationGuard.Core");
            Assert.Equal($"[{version}]", (string?)core.Attribute("version"));
        }
        finally
        {
            Directory.Delete(output, recursive: true);
        }
    }
}
