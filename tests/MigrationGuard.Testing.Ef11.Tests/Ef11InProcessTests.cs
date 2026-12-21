using MigrationGuard.Core;
using MigrationGuard.FixturesEf11;

namespace MigrationGuard.Testing.Ef11.Tests;

/// <summary>
/// The primary (in-process) mode on EF Core 11: the Testing package, compiled against EF Core 8.0.10
/// (its lower bound), analyzes migrations scaffolded by the EF 11 toolchain inside a net11 test process.
/// </summary>
public class Ef11InProcessTests
{
    [Fact]
    public void Assert_Ef11Context_ThrowsWithMC0001ForTheDropMigrationOnly()
    {
        MigrationGuardException ex = Assert.Throws<MigrationGuardException>(() =>
            MigrationCheck.Assert<Ef11Context>(o => o.Provider = DbProvider.PostgreSql(17)));

        // The id comes from [Migration], not from EF 11's "_<id>_<Name>" class name. The InitialCreate
        // index sits on a brand-new table, so it is not flagged (MC0003 new-table exemption). Neither are
        // the two migrations that create and drop an index concurrently: Npgsql 11 generates CONCURRENTLY
        // for both (MC0003, MC0018).
        Diagnostic diagnostic = Assert.Single(ex.Diagnostics);
        Assert.Equal(RuleIds.MC0001, diagnostic.RuleId);
        Assert.Equal("20261220211251_Ef11DropWidgetLegacy", diagnostic.MigrationId);
        Assert.Contains("MC0001", ex.Message);
    }

    [Fact]
    public void Read_SymbolsEmbeddedInTheAssembly_GiveTheStatementAndTheFirstLineOfUp()
    {
        MigrationInfo migration = MigrationLoader
            .Load(typeof(Ef11Context).Assembly, typeof(Ef11Context), DbProvider.PostgreSql(17).ActiveProvider)
            .Single(m => m.Id == "20261220211251_Ef11DropWidgetLegacy");

        SourceLocation? statement = migration.LocationOf(Assert.Single(migration.UpOperations));
        Assert.EndsWith("20261220211251_Ef11DropWidgetLegacy.cs", statement?.FilePath, StringComparison.Ordinal);
        Assert.Equal(13, statement?.Line);
        Assert.Equal(statement?.FilePath, migration.Location?.FilePath);
        // An optimized build starts at the first statement, a debug build at the opening brace above it.
        Assert.InRange(migration.Location!.Line, 12, 13);
    }
}
