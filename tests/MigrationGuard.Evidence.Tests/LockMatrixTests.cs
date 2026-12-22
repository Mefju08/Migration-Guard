using MigrationGuard.LockLab;

namespace MigrationGuard.Evidence.Tests;

public sealed class LockMatrixTests
{
    private static readonly IReadOnlyList<LockLab.Evidence> Recorded =
        [.. EvidenceFiles.ReadAll().Where(e => e.EfCoreMajor == LockLab.Evidence.ReferenceEfCoreMajor)];

    [Fact]
    public void Versions_with_the_same_result_share_a_row() =>
        Assert.Contains("| Create an index | 15–19 | SHARE | run | **wait** |", Render(Recorded));

    [Fact]
    public void A_version_with_another_result_gets_its_own_row()
    {
        string page = Render(WithCreateIndex("17", result => result with
        {
            Steps = [result.Steps[0] with { Locks = [new TableLock("orders", "EXCLUSIVE", false, true)] }],
        }));

        Assert.Contains("| Create an index | 15, 16, 18, 19 | SHARE |", page);
        Assert.Contains("| Create an index | 17 | EXCLUSIVE |", page);
    }

    [Fact]
    public void A_missing_result_is_visible() =>
        Assert.Contains(
            "| Create an index | 19 | – | – | – | – | Error | **not measured** |",
            Render(WithCreateIndex("19", _ => null)));

    private static string Render(IReadOnlyList<LockLab.Evidence> evidence) => LockMatrix.Render(evidence, EvidenceFiles.ReadTransactions());

    private static IReadOnlyList<LockLab.Evidence> WithCreateIndex(string version, Func<CaseResult, CaseResult?> change) =>
    [
        .. Recorded.Select(e => e.Engine != "postgresql" || e.Version != version ? e : e with
        {
            Cases = [.. e.Cases.Select(c => c.Id == "mc0003-create-index" ? change(c) : c).OfType<CaseResult>()],
        }),
    ];
}
