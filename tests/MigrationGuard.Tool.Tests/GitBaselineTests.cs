namespace MigrationGuard.Tool.Tests;

/// <summary>Pins the behaviour of the real <c>git rev-parse</c> and <c>git grep</c> the feature relies on.</summary>
public sealed class GitBaselineTests : IDisposable
{
    private readonly TempGitRepository _repository = new();

    public void Dispose() => _repository.Dispose();

    [Theory]
    [InlineData("[Migration(\"1_A\")]", "1_A")]
    [InlineData("  [ Migration ( \"1_A\" ) ]", "1_A")]
    [InlineData("[MigrationAttribute(\"1_A\")]", "1_A")]
    [InlineData("[Microsoft.EntityFrameworkCore.Migrations.Migration(\"1_A\")]", "1_A")]
    [InlineData("[global::Microsoft.EntityFrameworkCore.Migrations.Migration(\"1_A\")]", "1_A")]
    [InlineData("[Migration(\"1_A\")] class A; [Migration(\"2_B\")] class B;", "1_A", "2_B")]
    [InlineData("[Migration(\"1_Zażółć\")]", "1_Zażółć")]
    [InlineData("[DataMigration(\"1_A\")]")]     // someone else's attribute
    [InlineData("[Migration(Ids.First)]")]       // unreadable without a compiler: stays analyzed
    [InlineData("var id = \"1_A\";")]
    public void Read_RecognizesTheMigrationAttribute(string source, params string[] expected)
    {
        _repository.Write("src/A.Designer.cs", source);
        _repository.Commit();
        string sha = _repository.HeadSha();

        GitBaseline baseline = Read(sha);

        Assert.Equal(expected, baseline.MigrationIds.Order(StringComparer.Ordinal));
        Assert.Equal(sha[..7], baseline.ShortSha);
    }

    [Fact]
    public void Read_ReadsOnlyCSharpFiles()
    {
        _repository.Write("notes.txt", "[Migration(\"1_A\")]");
        _repository.Write("B.cs", "[Migration(\"2_B\")]");
        _repository.Commit();

        Assert.Equal(["2_B"], Read("HEAD").MigrationIds);
    }

    [Fact]
    public void Read_IgnoresAttributesAndSettingsMeantForPeople()
    {
        // "-diff" is common on generated files, and makes git treat them as binary.
        _repository.Write(".gitattributes", "*.Designer.cs -diff");
        _repository.Write("A.Designer.cs", "[Migration(\"1_A\")]");
        _repository.Commit();
        _repository.Configure(
            "[grep]\n\tlineNumber = true\n\tcolumn = true\n\tpatternType = fixed\n[color]\n\tui = always\n");

        Assert.Equal(["1_A"], Read("HEAD").MigrationIds);
    }

    [Fact]
    public void Read_ComparesIdsIgnoringCase()
    {
        _repository.Write("A.cs", "[Migration(\"1_abc\")]");
        _repository.Commit();

        Assert.Contains("1_ABC", Read("HEAD").MigrationIds);
    }

    [Fact]
    public void Read_GitExceedsTheTimeout_Fails()
    {
        _repository.Commit();

        TimeoutException ex = Assert.Throws<TimeoutException>(() =>
            GitBaseline.Read("HEAD", _repository.Root, Environment.GetEnvironmentVariable("PATH"), TimeSpan.Zero));

        Assert.Contains("git", ex.Message);
    }

    private GitBaseline Read(string gitRef) =>
        GitBaseline.Read(gitRef, _repository.Root, Environment.GetEnvironmentVariable("PATH"));
}
