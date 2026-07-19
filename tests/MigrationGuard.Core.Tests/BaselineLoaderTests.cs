namespace MigrationGuard.Core.Tests;

public class BaselineLoaderTests
{
    [Fact]
    public void Parse_ArrayOfIds_LoadsThem()
    {
        IReadOnlySet<string> ids = BaselineLoader.Parse("""["20240101_InitialCreate", "20240115_AddOrders"]""");

        Assert.Equal(2, ids.Count);
        Assert.Contains("20240101_InitialCreate", ids);
    }

    [Fact]
    public void Parse_NullElement_ThrowsFormatExceptionInsteadOfCrashing()
    {
        // A null element used to crash HashSet construction (ArgumentNullException) — now a clear error.
        Assert.Throws<FormatException>(() => BaselineLoader.Parse("""["ok", null]"""));
    }

    [Fact]
    public void Parse_EmptyArray_IsEmptySet()
    {
        Assert.Empty(BaselineLoader.Parse("[]"));
    }

    [Fact]
    public void Parse_NotAnArray_ThrowsFormatException()
    {
        Assert.Throws<FormatException>(() => BaselineLoader.Parse("""{ "not": "an array" }"""));
    }
}
