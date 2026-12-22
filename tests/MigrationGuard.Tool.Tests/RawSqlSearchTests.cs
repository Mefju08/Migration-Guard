using Microsoft.EntityFrameworkCore.Migrations.Operations;
using MigrationGuard.Core.Release;

namespace MigrationGuard.Tool.Tests;

public class RawSqlSearchTests
{
    [Theory]
    [InlineData("CREATE VIEW v AS SELECT Bio FROM Customers", true)]
    [InlineData("CREATE INDEX ix ON Customers (lower(\"Bio\"))", true)]
    [InlineData("CREATE VIEW v AS SELECT Biology FROM Customers", false)]
    // Moving data leaves nothing behind that would use the column.
    [InlineData("UPDATE Customers SET About = Bio", false)]
    [InlineData("  update Customers set About = Bio;\nDELETE FROM Customers WHERE Bio = ''; INSERT INTO a SELECT Bio FROM b;\n", false)]
    // T-SQL needs no semicolon, so the first word alone does not tell.
    [InlineData("UPDATE Customers SET About = Bio\nCREATE TRIGGER t ON Customers AFTER INSERT AS PRINT 1", true)]
    [InlineData("UPDATE Customers SET About = Bio\nEXEC sp_refresh", true)]
    [InlineData("UPDATE Customers SET About = Bio; ALTER TABLE Customers ADD CHECK (Bio <> '')", true)]
    [InlineData("UPDATE Customers SET About = Bio; SELECT 1", true)]
    [InlineData("UPDATE Customers SET About = Bio /*!50000 , x = 1 */", true)]
    [InlineData("UPDATE Customers SET About = Bio /*M!100000 , x = 1 */", true)]
    // Text in quotes is not told from statements, which errs towards a mention.
    [InlineData("UPDATE Customers SET About = Bio || '; '", true)]
    [InlineData("DO $$ BEGIN UPDATE Customers SET About = Bio; END $$", true)]
    [InlineData("-- fill\nUPDATE Customers SET About = Bio", true)]
    [InlineData("INSERTED Bio", true)]
    public void MayLeaveUseOf(string sql, bool expected) =>
        Assert.Equal(expected, RawSqlSearch.MayLeaveUseOf(new SqlOperation { Sql = sql }, ["About2", "Bio"]));
}
