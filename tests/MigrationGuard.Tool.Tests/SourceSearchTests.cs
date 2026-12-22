using System.Text;
using MigrationGuard.Core;
using MigrationGuard.Core.Release;

namespace MigrationGuard.Tool.Tests;

public sealed class SourceSearchTests : IDisposable
{
    private readonly TempGitRepository _repository = new();

    public void Dispose() => _repository.Dispose();

    [Theory]
    [InlineData("SELECT Bio FROM Customers", 1)]
    [InlineData("select bio from customers", 1)]
    [InlineData("new { customer.Bio }", 1)]
    [InlineData("WHERE \"Bio\" = @Bio", 1)]        // one line, however often
    [InlineData("a\nBio\r\nb\nBIO", 2)]
    [InlineData("Biology, SymBio, Bio2, _Bio, Bio_x", 0)]
    [InlineData("SymBio Bio", 1)]                    // a later whole word on the line
    [InlineData("ŻBio Bioż", 0)]
    [InlineData("", 0)]
    public void Find_MatchesWholeWordsIgnoringCase(string content, int expected)
    {
        _repository.Write("src/Report.sql", content);
        _repository.Commit();

        Assert.Equal(expected, FindOne("Bio").Count);
    }

    [Fact]
    public void Find_ReportsTheFirstPlacesAndCountsAll()
    {
        _repository.Write("b.sql", "Bio\nBio");
        _repository.Write("a/x.cs", "\n\nBio");
        _repository.Write("a/y.cs", "Bio");
        _repository.Commit();

        SourceMentions actual = FindOne("Bio");

        Assert.Equal([new SourceLocation("a/x.cs", 3), new SourceLocation("a/y.cs", 1), new SourceLocation("b.sql", 1)], actual.First);
        Assert.Equal(4, actual.Count);
    }

    [Fact]
    public void Find_KeepsObjectsApart_AndTakesAnyNameOfAnObject()
    {
        _repository.Write("a.cs", "cat_lives\nLives\nOrder Details\nOrder");
        _repository.Commit();

        SourceSearchResult actual = Find([["cat_lives", "Lives"], ["Order"], ["Order Details"], ["Bio"]]);

        Assert.Equal([2, 2, 1, 0], actual.Mentions.Select(mentions => mentions.Count));
    }

    [Fact]
    public void Find_IgnoresCaseOutsideAscii()
    {
        _repository.Write("a.sql", "SELECT ŻÓŁĆ");
        _repository.Commit();

        Assert.Equal(1, FindOne("żółć").Count);
    }

    [Theory]
    [InlineData("utf-16", true)]
    [InlineData("utf-16BE", true)]
    [InlineData("utf-32", true)]
    [InlineData("utf-8", true)]
    [InlineData("utf-16", false)]
    [InlineData("utf-16BE", false)]
    public void Find_ReadsEveryUnicodeEncoding(string encodingName, bool byteOrderMark)
    {
        // Management Studio saves scripts in UTF-16, which git grep does not search.
        var encoding = Encoding.GetEncoding(encodingName);
        byte[] text = encoding.GetBytes("-- zażółć\nSELECT Bio FROM Customers\n");
        File.WriteAllBytes(_repository.Write("report.sql", ""), byteOrderMark ? [.. encoding.GetPreamble(), .. text] : text);
        _repository.Commit();

        SourceMentions actual = FindOne("Bio");

        Assert.Equal([new SourceLocation("report.sql", 2)], actual.First);
        Assert.Equal(1, actual.Count);
    }

    [Fact]
    public void Find_ReadsFilesThatAttributesMarkAsBinary()
    {
        _repository.Write(".gitattributes", "*.sql -diff");
        _repository.Write("a.sql", "Bio");
        _repository.Commit();

        Assert.Equal(1, FindOne("Bio").Count);
    }

    [Fact]
    public void Find_SkipsExcludedFilesOnly()
    {
        _repository.Write("Migrations/1_Init.cs", "Bio");
        _repository.Write("other/1_Init.cs", "Bio");
        _repository.Commit();

        SourceMentions actual = Find([["Bio"]], "Migrations/1_Init.cs").Mentions.Single();

        Assert.Equal([new SourceLocation("other/1_Init.cs", 1)], actual.First);
    }

    [Fact]
    public void Find_ReadsTheCommitAndNotTheWorkingTree()
    {
        _repository.Write("a.sql", "Bio");
        _repository.Commit();
        _repository.Write("a.sql", "nothing");
        _repository.Write("b.sql", "Bio");

        Assert.Equal([new SourceLocation("a.sql", 1)], FindOne("Bio").First);
    }

    [Fact]
    public void Find_FileOverTheLimit_IsReportedAsUnread()
    {
        _repository.Write("dump.sql", new string(' ', 100) + "Bio");
        _repository.Write("small.sql", "Bio");
        _repository.Commit();

        SourceSearchResult actual = SourceSearch.Find(
            GitCommitTests.Resolve(_repository), [["Bio"]], new HashSet<string>(), maxFileSize: 50);

        Assert.Equal(["dump.sql"], actual.UnreadFiles);
        Assert.Equal(1, actual.Mentions.Single().Count);
    }

    [Fact]
    public void Find_PartialClone_FailsInsteadOfFindingNothing()
    {
        _repository.Write("a.sql", "Bio");
        _repository.Commit();
        using TempGitRepository clone = _repository.PartialClone();

        Assert.Throws<InvalidOperationException>(
            () => SourceSearch.Find(GitCommitTests.Resolve(clone), [["Bio"]], new HashSet<string>()));
    }

    private SourceMentions FindOne(string name) => Find([[name]]).Mentions.Single();

    private SourceSearchResult Find(string[][] objects, params string[] excluded)
    {
        SourceSearchResult result = SourceSearch.Find(
            GitCommitTests.Resolve(_repository), objects, excluded.ToHashSet(StringComparer.Ordinal));
        Assert.Empty(result.UnreadFiles);
        return result;
    }
}
