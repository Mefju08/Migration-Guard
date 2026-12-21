using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace MigrationGuard.Core.Tests;

/// <summary>
/// The loader points every operation at the statement in <c>Up</c> that added it (ADR-005). The migrations
/// below record their own line numbers with <see cref="Here"/>, so the expectations survive edits to this file.
/// Those that call something else last read a property after it: without that the runtime may replace the frame
/// of <c>Up</c> with the call (seen with <c>DOTNET_TieredCompilation=0</c>).
/// </summary>
public class SourceLocationTests
{
    private const string Npgsql = "Npgsql.EntityFrameworkCore.PostgreSQL";

    private static int s_line;

    /// <summary>Records the line it is called on; called on the line of the statement under test.</summary>
    private static MigrationBuilder Here(MigrationBuilder builder, [CallerLineNumber] int line = 0)
    {
        s_line = line;
        return builder;
    }

    private static string ThisFile([CallerFilePath] string path = "") => path;

    private static void AddFromHelper(MigrationBuilder builder) => builder.DropTable("helper");

    private sealed class Direct : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable("first");
            Here(migrationBuilder).DropTable("last");
        }
    }

    private sealed class Loop : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            foreach (string table in new[] { "a", "b" })
                Here(migrationBuilder).DropTable(table);
        }
    }

    private sealed class Lambda : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            Action<string> drop = table => migrationBuilder.DropTable(table);
            Here(migrationBuilder); drop("a");
            _ = migrationBuilder.ActiveProvider;
        }
    }

    private sealed class Helper : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            AddFromHelper(Here(migrationBuilder));
            _ = migrationBuilder.ActiveProvider;
        }
    }

    private sealed class GrabbedList : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            List<MigrationOperation> operations = Here(migrationBuilder).Operations;
            operations.Add(new DropTableOperation { Name = "a" });
            operations.AddRange([new DropTableOperation { Name = "b" }, new DropTableOperation { Name = "c" }]);
        }
    }

    private sealed class RemovesAndReplaces : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable("a");
            migrationBuilder.DropTable("b");
            migrationBuilder.Operations.Clear();
            Here(migrationBuilder).DropTable("c");
        }
    }

    private class BaseUp : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            Here(migrationBuilder).DropTable("base");
        }
    }

    private sealed class InheritsUp : BaseUp;

    private sealed class CallsBaseUp : BaseUp
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            base.Up(migrationBuilder);
            _ = migrationBuilder.ActiveProvider;
        }
    }

    private sealed class ReplacesUpOperations : BaseUp
    {
        public override IReadOnlyList<MigrationOperation> UpOperations => [new DropTableOperation { Name = "other" }];
    }

    [Theory]
    [InlineData(typeof(Direct), 2)]
    [InlineData(typeof(Loop), 2)]
    [InlineData(typeof(Lambda), 1)]
    [InlineData(typeof(Helper), 1)]
    [InlineData(typeof(GrabbedList), 3)]
    [InlineData(typeof(RemovesAndReplaces), 1)]
    [InlineData(typeof(InheritsUp), 1)]
    [InlineData(typeof(CallsBaseUp), 1)]
    public void Read_PointsTheOperationAtTheStatementThatAddedIt(Type migrationType, int operations)
    {
        MigrationInfo migration = MigrationLoader.Read(migrationType, Npgsql);

        Assert.Equal(operations, migration.UpOperations.Count);
        SourceLocation? location = migration.LocationOf(migration.UpOperations[^1]);
        Assert.NotNull(location);
        Assert.Equal(ThisFile(), location.FilePath);
        Assert.Equal(s_line, location.Line);
    }

    [Fact]
    public void Read_EveryOperationHasItsOwnLine()
    {
        MigrationInfo migration = MigrationLoader.Read(typeof(Direct), Npgsql);

        Assert.Equal(s_line - 1, migration.LocationOf(migration.UpOperations[0])?.Line);
        Assert.Equal(s_line, migration.LocationOf(migration.UpOperations[1])?.Line);
    }

    [Fact]
    public void Read_LocationIsTheFirstLineOfUp()
    {
        MigrationInfo migration = MigrationLoader.Read(typeof(InheritsUp), Npgsql);

        Assert.NotNull(migration.Location);
        Assert.Equal(ThisFile(), migration.Location.FilePath);
        // An optimized build starts at the first statement, a debug build at the opening brace above it.
        Assert.InRange(migration.Location.Line, s_line - 1, s_line);
    }

    [Fact]
    public void Read_OverriddenUpOperations_AreReadAsTheyAreAndPointAtNoStatement()
    {
        // EF Core executes what the property returns, so that is what must be analyzed.
        MigrationInfo migration = MigrationLoader.Read(typeof(ReplacesUpOperations), Npgsql);

        var operation = Assert.IsType<DropTableOperation>(Assert.Single(migration.UpOperations));
        Assert.Equal("other", operation.Name);
        Assert.Null(migration.LocationOf(operation));
        Assert.NotNull(migration.Location);
    }

    [Fact]
    public void Read_AssemblyLoadedFromMemory_IsAnalyzedWithoutLocations()
    {
        var context = new AssemblyLoadContext("in-memory", isCollectible: true);
        using var assembly = new MemoryStream(File.ReadAllBytes(typeof(SourceLocationTests).Assembly.Location));
        Type migrationType = context.LoadFromStream(assembly).GetType(typeof(Direct).FullName!, throwOnError: true)!;

        MigrationInfo migration = MigrationLoader.Read(migrationType, Npgsql);

        Assert.Equal(2, migration.UpOperations.Count);
        Assert.Null(migration.Location);
        Assert.Null(migration.LocationOf(migration.UpOperations[0]));
    }

    [Fact]
    public void LocationOf_UnknownOperation_IsNull()
    {
        var known = new DropTableOperation { Name = "a" };
        var migration = new MigrationInfo(
            "1_Known", [known], [], location: new SourceLocation("a.cs", 5),
            operationLocations: new Dictionary<MigrationOperation, SourceLocation> { [known] = new("a.cs", 7) });

        Assert.Equal(new SourceLocation("a.cs", 7), migration.LocationOf(known));
        Assert.Null(migration.LocationOf(new DropTableOperation { Name = "a" }));
    }
}
