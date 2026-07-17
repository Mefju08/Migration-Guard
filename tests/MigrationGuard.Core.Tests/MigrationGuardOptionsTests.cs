namespace MigrationGuard.Core.Tests;

public class MigrationGuardOptionsTests
{
    [Fact]
    public void Disable_SetsSeverityToNone()
    {
        var options = new MigrationGuardOptions();

        options.Disable(RuleIds.MC0017);

        Assert.Equal(Severity.None, options.Build().SeverityOverrides[RuleIds.MC0017]);
    }

    [Fact]
    public void SeverityAndDisable_Chain()
    {
        var options = new MigrationGuardOptions();

        options.Severity(RuleIds.MC0009, Severity.Warning).Disable(RuleIds.MC0017);

        MigrationGuardConfiguration config = options.Build();
        Assert.Equal(Severity.Warning, config.SeverityOverrides[RuleIds.MC0009]);
        Assert.Equal(Severity.None, config.SeverityOverrides[RuleIds.MC0017]);
    }

    [Fact]
    public void Build_SnapshotsOverrides_SoLaterMutationDoesNotLeak()
    {
        var options = new MigrationGuardOptions();
        options.Disable(RuleIds.MC0017);

        MigrationGuardConfiguration config = options.Build();
        options.Severity(RuleIds.MC0001, Severity.Info);

        Assert.DoesNotContain(RuleIds.MC0001, config.SeverityOverrides.Keys);
    }
}
