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
    public void Severity_UnknownRuleId_Throws()
    {
        var options = new MigrationGuardOptions();

        // A typo'd rule id that overrides nothing must fail loudly, not silently.
        Assert.Throws<ArgumentException>(() => options.Severity("MC017", Severity.Warning));
        Assert.Throws<ArgumentException>(() => options.Disable("MC9999"));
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

    private sealed class StubRule(string id) : IMigrationRule
    {
        public string Id => id;

        public IEnumerable<Diagnostic> Analyze(MigrationInfo migration, AnalysisContext ctx) => [];
    }

    [Fact]
    public void AddRule_ChainsAndReachesTheConfiguration()
    {
        var first = new StubRule("APP0001");
        var second = new StubRule("APP0002");

        MigrationGuardConfiguration config = new MigrationGuardOptions().AddRule(first).AddRule(second).Build();

        Assert.Equal([first, second], config.Rules);
    }

    [Fact]
    public void Build_SnapshotsRules_SoLaterMutationDoesNotLeak()
    {
        MigrationGuardOptions options = new MigrationGuardOptions().AddRule(new StubRule("APP0001"));

        MigrationGuardConfiguration config = options.Build();
        options.AddRule(new StubRule("APP0002"));

        Assert.Equal("APP0001", Assert.Single(config.Rules).Id);
    }

    [Fact]
    public void WithProvider_KeepsAddedRules()
    {
        MigrationGuardConfiguration config = new MigrationGuardOptions().AddRule(new StubRule("APP0001")).Build();

        Assert.Equal("APP0001", Assert.Single(config.WithProvider(DbProvider.PostgreSql(16)).Rules).Id);
    }

    [Fact]
    public void AddRule_Null_Throws() =>
        Assert.Throws<ArgumentNullException>(() => new MigrationGuardOptions().AddRule(null!));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public void AddRule_BlankId_Throws(string? id) =>
        Assert.ThrowsAny<ArgumentException>(() => new MigrationGuardOptions().AddRule(new StubRule(id!)));

    [Theory]
    [InlineData("MC0003")]
    [InlineData("MC0019")] // no such rule yet, but a future release may add it
    [InlineData("mc0019")]
    public void AddRule_IdReservedForBuiltInRules_Throws(string id)
    {
        ArgumentException ex = Assert.Throws<ArgumentException>(() =>
            new MigrationGuardOptions().AddRule(new StubRule(id)));

        Assert.Contains("reserved", ex.Message);
    }

    [Theory]
    [InlineData("MC001")]
    [InlineData("MC00190")]
    [InlineData("MCX001")]
    public void AddRule_IdOutsideTheReservedShape_IsAccepted(string id) =>
        Assert.Single(new MigrationGuardOptions().AddRule(new StubRule(id)).Build().Rules);

    [Fact]
    public void AddRule_DuplicateId_ThrowsIgnoringCase()
    {
        MigrationGuardOptions options = new MigrationGuardOptions().AddRule(new StubRule("APP0001"));

        ArgumentException ex = Assert.Throws<ArgumentException>(() => options.AddRule(new StubRule("app0001")));

        Assert.Contains("already", ex.Message);
    }

    [Fact]
    public void SeverityAndDisable_AcceptAddedRules()
    {
        MigrationGuardOptions options = new MigrationGuardOptions()
            .AddRule(new StubRule("APP0001"))
            .AddRule(new StubRule("APP0002"));

        MigrationGuardConfiguration config = options.Severity("APP0001", Severity.Warning).Disable("app0002").Build();

        Assert.Equal(Severity.Warning, config.SeverityOverrides["APP0001"]);
        Assert.Equal(Severity.None, config.SeverityOverrides["APP0002"]);
    }

    [Fact]
    public void Severity_BeforeAddRule_ThrowsAndSaysWhatToDo()
    {
        MigrationGuardOptions options = new MigrationGuardOptions().AddRule(new StubRule("APP0001"));

        ArgumentException ex = Assert.Throws<ArgumentException>(() => options.Severity("APP0002", Severity.Warning));

        Assert.Contains("MC0001", ex.Message);
        Assert.Contains("APP0001", ex.Message);
        Assert.Contains("AddRule", ex.Message);
    }
}
