using MigrationGuard.LockLab;

namespace MigrationGuard.Evidence.Tests;

public sealed class LockMatrixTests
{
    private static readonly IReadOnlyList<LockLab.Evidence> Recorded =
        [.. EvidenceFiles.ReadAll().Where(e => e.Build is null)];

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

    [Fact]
    public void Another_provider_has_a_row_only_where_its_result_differs()
    {
        string page = Render(EvidenceFiles.ReadAll());

        Assert.Contains("| Add a stored generated column | 8.4, 9.7, EF Core 8 with Pomelo | ALGORITHM=COPY, LOCK=SHARED |", page);
        Assert.Contains("| Add a stored generated column | 8.4, 9.7, EF Core 8 with Oracle's provider | ALGORITHM=INSTANT |", page);
        Assert.Contains("| Rename a table | 8.4, 9.7 | ALGORITHM=INSTANT |", page);
    }

    [Fact]
    public void Editions_are_named_only_where_they_differ()
    {
        string page = Render(Recorded);

        Assert.Contains("| Create an index | 2017–2025 | S | run | **wait** |", page);
        Assert.Contains("| Create an index configured with `IsCreatedOnline()` | 2017–2025 Enterprise | S | run | run |", page);
        Assert.Contains("| Create an index configured with `IsCreatedOnline()` | 2017–2025 Standard | – | – | – | error 1712: not in this edition |", page);
    }

    private static string Render(IReadOnlyList<LockLab.Evidence> evidence) => LockMatrix.Render(evidence, EvidenceFiles.ReadAllTransactions());

    private static IReadOnlyList<LockLab.Evidence> WithCreateIndex(string version, Func<CaseResult, CaseResult?> change) =>
    [
        .. Recorded.Select(e => e.Engine != "postgresql" || e.Version != version ? e : e with
        {
            Cases = [.. e.Cases.Select(c => c.Id == "mc0003-create-index" ? change(c) : c).OfType<CaseResult>()],
        }),
    ];
}
