using MigrationGuard.Annotations;

namespace MigrationGuard.Core.Tests;

public class SafeToRunReaderTests
{
    [SafeToRun("MC0001", "table is empty")]
    [SafeToRun("MC0003", "index verified 2026-07-12")]
    private sealed class AnnotatedMigration;

    private sealed class PlainMigration;

    [Fact]
    public void Read_ReturnsEverySuppression()
    {
        IReadOnlyList<SafeToRunSuppression> suppressions = SafeToRunReader.Read(typeof(AnnotatedMigration));

        Assert.Equal(2, suppressions.Count);
        Assert.Contains(suppressions, s => s.RuleId == "MC0001" && s.Reason == "table is empty");
        Assert.Contains(suppressions, s => s.RuleId == "MC0003" && s.Reason == "index verified 2026-07-12");
    }

    [Fact]
    public void Read_NoAnnotations_ReturnsEmpty()
    {
        Assert.Empty(SafeToRunReader.Read(typeof(PlainMigration)));
    }
}
