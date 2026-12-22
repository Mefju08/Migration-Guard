using MigrationGuard.LockLab;

namespace MigrationGuard.Evidence.Tests;

/// <summary>The comparison the workflow makes, on a recorded file with one thing changed.</summary>
public sealed class LabRunTests
{
    private static readonly LockLab.Evidence Recorded =
        EvidenceFiles.Read(Path.Combine(EvidenceFiles.DataDirectory, "postgresql-18.json"));

    [Fact]
    public void A_new_patch_release_that_behaves_the_same_is_no_difference() =>
        Assert.Empty(LabRun.Differences(Recorded, Recorded with { ServerVersion = "18.99" }));

    [Fact]
    public void A_changed_result_is_named()
    {
        CaseResult changed = Recorded.Cases[0] with
        {
            Steps = [Recorded.Cases[0].Steps[0] with { RewritesTable = true }],
        };

        Assert.Equal(
            ["mc0001-drop-column"],
            LabRun.Differences(Recorded, Recorded with { Cases = [changed, .. Recorded.Cases.Skip(1)] }));
    }

    [Fact]
    public void A_missing_case_a_missing_file_and_another_provider_are_differences()
    {
        Assert.Equal(["mc0001-drop-column"], LabRun.Differences(Recorded, Recorded with { Cases = [.. Recorded.Cases.Skip(1)] }));
        Assert.Equal(["the whole file"], LabRun.Differences(null, Recorded));
        Assert.Equal(["the whole file"], LabRun.Differences(Recorded, null));
        Assert.Empty(LabRun.Differences(null, null));
        Assert.Equal(
            ["the versions of EF Core or its provider"],
            LabRun.Differences(Recorded, Recorded with { ProviderVersion = "8.0.12" }));
    }

    [Fact]
    public void A_file_survives_reading_and_writing()
    {
        string path = Path.Combine(EvidenceFiles.DataDirectory, "postgresql-18.json");
        Assert.Equal(File.ReadAllText(path), EvidenceFiles.Read(path).ToJson());
    }
}
