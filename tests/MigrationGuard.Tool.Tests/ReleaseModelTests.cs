using System.Reflection;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using MigrationGuard.Core;
using MigrationGuard.Core.Release;

namespace MigrationGuard.Tool.Tests;

/// <summary>
/// Reads the models of real migrations with the EF Core next to them, and compares each with the schema that the
/// operations up to that migration build.
/// </summary>
public class ReleaseModelTests
{
    private const string PostgreSql = "Npgsql.EntityFrameworkCore.PostgreSQL";

    public static TheoryData<string> Versions => ReleaseFixture.Versions;

    /// <summary>Directory, framework and provider of the other fixtures.</summary>
    public static TheoryData<string, string, string> OtherFixtures => new()
    {
        { "MigrationGuard.Fixtures", "net8.0", PostgreSql },
        { "MigrationGuard.FixturesWeb", "net8.0", PostgreSql },
        { "MigrationGuard.FixturesPomelo", "net8.0", "Pomelo.EntityFrameworkCore.MySql" },
        { "MigrationGuard.FixturesOracle", "net8.0", "MySql.EntityFrameworkCore" },
#if NET10_0_OR_GREATER
        { "MigrationGuard.FixturesEf10", "net10.0", PostgreSql },
#endif
#if NET11_0_OR_GREATER
        { "MigrationGuard.FixturesEf11", "net11.0", PostgreSql },
        { "MigrationGuard.FixturesMicroting", "net11.0", "Microting.EntityFrameworkCore.MySql" },
#endif
    };

    [Theory]
    [MemberData(nameof(Versions))]
    public void Read_ModelOfEveryMigration_MapsWhatTheOperationsBuilt(string version)
    {
        string path = ReleaseFixture.AssemblyPath(version);

        Assert.Equal(
            [
                // Left the model one release before the database.
                $"{ReleaseFixture.Id(version, "Shop", "StopUsingBio")}: -Customers.Bio NOT NULL",
                // Scaffolded on a branch that did not have the other migration yet.
                $"{ReleaseFixture.Id(version, "Parallel", "AddRemarks")}: -Contacts.Phone NOT NULL",
                // Stay in the database, one more after each migration.
                $"{ReleaseFixture.Id(version, "Expand", "StopUsingBio")}: -Members.Bio NOT NULL",
                $"{ReleaseFixture.Id(version, "Expand", "StopUsingMotto")}: -Members.Bio NOT NULL",
                $"{ReleaseFixture.Id(version, "Expand", "StopUsingMotto")}: -Members.Motto",
                $"{ReleaseFixture.Id(version, "Expand", "StopUsingPhone")}: -Members.Bio NOT NULL",
                $"{ReleaseFixture.Id(version, "Expand", "StopUsingPhone")}: -Members.Motto",
                $"{ReleaseFixture.Id(version, "Expand", "StopUsingPhone")}: -Members.Phone NOT NULL",
            ],
            Differences(path, PostgreSql).Order(StringComparer.Ordinal));
    }

    [Theory]
    [MemberData(nameof(OtherFixtures))]
    public void Read_OtherProviders_MapsWhatTheOperationsBuilt(string project, string framework, string provider) =>
        Assert.Empty(Differences(ReleaseFixture.BuiltAssemblyPath(project, framework, project), provider));

    [Theory]
    [MemberData(nameof(Versions))]
    public void Read_DescribesEveryWayOfMapping(string version)
    {
        IReadOnlyList<ModelTable> model = ReadModel(
            ReleaseFixture.AssemblyPath(version), ReleaseFixture.Id(version, "Shapes", "ShapesInitialCreate"));

        string Table(string name)
        {
            ModelTable table = model.Single(table => table.Name == name);
            return $"{table.Schema}: {string.Join(", ", table.Entities)}";
        }

        string Column(string table, string column)
        {
            ModelColumn found = model.Single(t => t.Name == table).Columns.Single(c => c.Name == column);
            return $"{string.Join(", ", found.Properties)}{(found.IsRequired ? " required" : "")}";
        }

        Assert.Equal("app: Animal, Cat", Table("Animal"));
        Assert.Equal("app: Person", Table("People"));
        Assert.Equal("other: Hobby, HobbyDetails", Table("Hobbies"));
        Assert.Equal("app: Person", Table("Biographies"));
        Assert.Equal("app: HobbyPerson", Table("HobbyPerson"));
        Assert.Equal("app: Import", Table("Imports"));
        Assert.DoesNotContain(model, table => table.Name.Contains("summar", StringComparison.OrdinalIgnoreCase));

        Assert.Equal("Lives", Column("Animal", "cat_lives"));
        Assert.Equal("Street", Column("Animal", "Shelter_Street"));
        Assert.Equal("Chip", Column("Animal", "chip_json"));
        Assert.Equal("FullName required", Column("People", "full_name"));
        // A subtype with a table of its own requires the column, one that shares the table cannot.
        Assert.Equal("Street required", Column("CardPayments", "Billing_Street"));
        Assert.Equal("Street required", Column("Trucks", "Garage_Street"));
        Assert.Equal("Shadow", Column("People", "shadow_col"));
        Assert.Equal("Street required", Column("People", "Home_Street"));
        Assert.Equal("Metadata required", Column("People", "metadata_json"));
        Assert.Equal("Extra", Column("People", "Extra"));
        Assert.Equal("Tags", Column("People", "tags_json"));
        Assert.Equal("Biography required", Column("Biographies", "Biography"));
        if (version is not (ReleaseFixture.Ef8 or "Ef9"))
        {
            Assert.Equal("Contents required", Column("Parcels", "contents_json"));
            Assert.Equal("Customs", Column("Parcels", "Customs"));
            Assert.Equal("Stops required", Column("Parcels", "stops_json"));
            Assert.Equal("Street", Column("Parcels", "ReturnTo_Street"));
            Assert.Equal("Handling", Column("Parcels", "handling_json"));
            Assert.Equal("Terms required", Column("CardPayments", "terms_json"));
        }
    }

    [Theory]
    [MemberData(nameof(Versions))]
    public void Read_NamesTheTypeOfAColumn(string version)
    {
        ModelTable customers = ReadModel(ReleaseFixture.AssemblyPath(version), ReleaseFixture.Id(version, "Shop", "InitialCreate"))
            .Single(table => table.Name == "Customers");

        Assert.Equal(
            ["Bio text", "Id integer", "Name text", "Notes text"],
            customers.Columns.Select(column => $"{column.Name} {column.Type}").Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Read_TargetWithoutEfCore_FailsInsteadOfUsingTheOneOfTheTool()
    {
        // EF Core 8 of the tool would read the model of a later version wrongly.
        // Not in the temp directory: the assembly stays locked until this process ends.
        string directory = Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory, "without-ef-core")).FullName;
        string source = ReleaseFixture.AssemblyPath(ReleaseFixture.Ef8);
        string path = Path.Combine(directory, Path.GetFileName(source));
        File.Copy(source, path, overwrite: true);

        Exception ex = Assert.ThrowsAny<Exception>(
            () => ReadModel(path, ReleaseFixture.Id(ReleaseFixture.Ef8, "Shop", "InitialCreate")));

        Assert.Contains("Microsoft.EntityFrameworkCore", ex.Message);
    }

    [Theory]
    [InlineData(typeof(UnmappedProperty), "Customer.Bio")]
    [InlineData(typeof(UnmappedComplexTypeProperty), "Address.Street")]
    public void Read_PropertyWithoutAColumn_FailsInsteadOfLeavingItOut(Type migration, string property)
    {
        InvalidOperationException ex = Assert.Throws<InvalidOperationException>(() => MigrationModelReader.Read(migration));

        Assert.Equal($"the model has no column for the property {property}", ex.Message);
    }

    [Fact]
    public void Read_ModelThatNamesNoType_LeavesItOut()
    {
        ModelTable customers = Assert.Single(MigrationModelReader.Read(typeof(UntypedModel)));

        Assert.Equal([null, null], customers.Columns.Select(column => column.Type));
    }

    [Fact]
    public void Read_ColumnWithFacets_KeepsThemThroughJson()
    {
        ModelTable[] tables = JsonSerializer.Deserialize<ModelTable[]>(MigrationModelReader.ReadAsJson(typeof(ModelWithFacets)))!;

        Assert.Equal(
            [
                new ColumnFacets(),
                new ColumnFacets(MaxLength: 100, IsUnicode: false, IsFixedLength: true),
                new ColumnFacets(Precision: 18, Scale: 4),
                new ColumnFacets(IsRowVersion: true),
            ],
            Assert.Single(tables).Columns.OrderBy(column => column.Name).Select(column => column.Facets));
    }

    private sealed class ModelWithFacets : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
        }

        protected override void BuildTargetModel(ModelBuilder modelBuilder) => modelBuilder.Entity("Shop.Customer", customer =>
        {
            customer.Property<int>("A");
            customer.Property<string>("B").HasMaxLength(100).IsUnicode(false).IsFixedLength();
            customer.Property<decimal>("C").HasPrecision(18, 4);
            customer.Property<byte[]>("D").IsRowVersion();
            customer.HasKey("A");
            customer.ToTable("Customers");
        });
    }

    /// <summary>EF Core 2 wrote only the types that the project chose.</summary>
    private sealed class UntypedModel : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
        }

        protected override void BuildTargetModel(ModelBuilder modelBuilder) => modelBuilder.Entity("Shop.Customer", customer =>
        {
            customer.Property<int>("Id");
            customer.Property<string>("Bio");
            customer.HasKey("Id");
            customer.ToTable("Customers");
        });
    }

    /// <summary>Stands for a mapping of a later EF Core: the property has no column that this version can name.</summary>
    private sealed class UnmappedProperty : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
        }

        protected override void BuildTargetModel(ModelBuilder modelBuilder) => modelBuilder.Entity("Shop.Customer", customer =>
        {
            customer.Property<int>("Id");
            customer.Property<string>("Bio").Metadata.SetColumnName(null, StoreObjectIdentifier.Table("Customers"));
            customer.HasKey("Id");
            customer.ToTable("Customers");
        });
    }

    private sealed class UnmappedComplexTypeProperty : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
        }

        protected override void BuildTargetModel(ModelBuilder modelBuilder) => modelBuilder.Entity("Shop.Customer", customer =>
        {
            customer.Property<int>("Id");
            customer.ComplexProperty<Dictionary<string, object>>("Home", "Shop.Customer.Home#Address", home => home
                .Property<string>("Street").Metadata.SetColumnName(null, StoreObjectIdentifier.Table("Customers")));
            customer.HasKey("Id");
            customer.ToTable("Customers");
        });
    }

    private static IReadOnlyList<ModelTable> ReadModel(string assemblyPath, string migrationId)
    {
        var target = new MigrationsLoadContext(assemblyPath);
        Type migration = MigrationTypes(target.LoadFromAssemblyPath(assemblyPath))
            .Single(type => MigrationLoader.MigrationIdOf(type) == migrationId);
        return new ReleaseModelLoadContext(target).Read(migration.FullName!);
    }

    private static IEnumerable<Type> MigrationTypes(Assembly assembly)
    {
        Type?[] types;
        try
        {
            types = assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException ex)
        {
            // The web application has controllers, and this host does not run with ASP.NET Core.
            types = ex.Types;
        }

        return types.OfType<Type>().Where(type => !type.IsAbstract && typeof(Migration).IsAssignableFrom(type));
    }

    private static List<string> Differences(string assemblyPath, string provider)
    {
        var target = new MigrationsLoadContext(assemblyPath);
        var reader = new ReleaseModelLoadContext(target);
        var differences = new List<string>();
        int compared = 0;
        foreach (var context in MigrationTypes(target.LoadFromAssemblyPath(assemblyPath))
                     .GroupBy(type => type.GetCustomAttributesData()
                         .FirstOrDefault(data => data.AttributeType.Name == "DbContextAttribute")?.ConstructorArguments[0].Value))
        {
            var schema = new Dictionary<string, bool>();
            foreach (Type migration in context.OrderBy(MigrationLoader.MigrationIdOf, StringComparer.Ordinal))
            {
                MigrationInfo info = MigrationLoader.Read(migration, provider);
                foreach (MigrationOperation operation in info.UpOperations)
                    Apply(operation, schema);

                // Import is mapped, but EF Core does not create its table.
                Dictionary<string, bool> model = reader.Read(migration.FullName!)
                    .Where(table => table.Name != "Imports")
                    .SelectMany(table => table.Columns.Select(column => (Name: $"{Qualify(table.Schema, table.Name)}.{column.Name}", column.IsRequired)))
                    .ToDictionary(column => column.Name, column => column.IsRequired);
                differences.AddRange(Describe(schema).Except(Describe(model)).Order().Select(column => $"{info.Id}: -{column}"));
                differences.AddRange(Describe(model).Except(Describe(schema)).Order().Select(column => $"{info.Id}: +{column}"));
                compared++;
            }
        }

        Assert.NotEqual(0, compared);
        return differences;
    }

    private static IEnumerable<string> Describe(Dictionary<string, bool> columns) =>
        columns.Select(column => column.Key + (column.Value ? " NOT NULL" : ""));

    private static string Qualify(string? schema, string table) => schema is null ? table : $"{schema}.{table}";

    /// <summary>Keeps the columns that exist after the operation; the value says whether one is <c>NOT NULL</c>.</summary>
    private static void Apply(MigrationOperation operation, Dictionary<string, bool> columns)
    {
        void Move(string from, string to)
        {
            foreach (string column in columns.Keys.Where(key => key.StartsWith(from, StringComparison.Ordinal)).ToArray())
            {
                columns.Remove(column, out bool required);
                columns[to + column[from.Length..]] = required;
            }
        }

        switch (operation)
        {
            case CreateTableOperation create:
                foreach (AddColumnOperation column in create.Columns)
                    columns[$"{Qualify(create.Schema, create.Name)}.{column.Name}"] = !column.IsNullable;
                break;
            case DropTableOperation drop:
                foreach (string column in columns.Keys.Where(key => key.StartsWith($"{Qualify(drop.Schema, drop.Name)}.", StringComparison.Ordinal)).ToArray())
                    columns.Remove(column);
                break;
            case AddColumnOperation add:
                columns[$"{Qualify(add.Schema, add.Table)}.{add.Name}"] = !add.IsNullable;
                break;
            case AlterColumnOperation alter:
                columns[$"{Qualify(alter.Schema, alter.Table)}.{alter.Name}"] = !alter.IsNullable;
                break;
            case DropColumnOperation drop:
                columns.Remove($"{Qualify(drop.Schema, drop.Table)}.{drop.Name}");
                break;
            case RenameColumnOperation rename:
                string table = Qualify(rename.Schema, rename.Table);
                if (columns.Remove($"{table}.{rename.Name}", out bool isRequired))
                    columns[$"{table}.{rename.NewName}"] = isRequired;
                break;
            case RenameTableOperation rename:
                Move(
                    $"{Qualify(rename.Schema, rename.Name)}.",
                    $"{Qualify(rename.NewSchema ?? rename.Schema, rename.NewName ?? rename.Name)}.");
                break;
        }
    }
}
