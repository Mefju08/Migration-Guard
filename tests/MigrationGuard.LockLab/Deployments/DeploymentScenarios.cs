using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations;

namespace MigrationGuard.LockLab;

/// <summary>A required column that a new version stops mapping, and what its migration does with it.</summary>
/// <param name="Id">The same on every engine.</param>
/// <param name="Title">For the page.</param>
/// <param name="Releases">What is deployed one after the other.</param>
public sealed record DeploymentScenario(string Id, string Title, params Release[] Releases)
{
    public const string LeftAsItIs = "LeftAsItIs";
    public const string LeftAsItIsWithoutStrictMode = "LeftAsItIsWithoutStrictMode";
    public const string ServerEnum = "ServerEnumLeftAsItIs";
    public const string MadeNullable = "MadeNullable";
    public const string GivenDefault = "GivenDefault";
    public const string DefaultFromAddColumn = "DefaultFromAddColumn";
    public const string AlteredAfterDefault = "AlteredAfterDefault";
    public const string UniqueIndexKept = "UniqueIndexKept";
    public const string UniqueIndexDropped = "UniqueIndexDropped";
    public const string ForeignKeyKept = "ForeignKeyKept";
    public const string ForeignKeyDropped = "ForeignKeyDropped";
    public const string ForeignKeyWithExistingParent = "ForeignKeyWithExistingParent";
    public const string DroppedAtOnce = "DroppedAtOnce";
    public const string TwoReleases = "TwoReleases";

    /// <summary>The only engine it is measured on; null for all.</summary>
    public string? OnlyOn { get; init; }

    /// <summary>Run on every connection of the application.</summary>
    public string? SessionSql { get; init; }

    public static IReadOnlyList<DeploymentScenario> All { get; } =
    [
        new(LeftAsItIs, "left as it is", Stop<Customer>(_ => { })),
        new(LeftAsItIsWithoutStrictMode, "left as it is, `sql_mode` without strict mode", Stop<Customer>(_ => { }))
        {
            OnlyOn = "mysql",
            SessionSql = "SET SESSION sql_mode = 'NO_ENGINE_SUBSTITUTION'",
        },
        new(ServerEnum, "a column of the type `enum`, left as it is",
            Stop<Customer>(_ => { }) with
            {
                Before = m => m.AlterColumn<string>(
                    "Bio", "customers", "enum('text','other')", nullable: false, oldClrType: typeof(string), oldMaxLength: 100),
            })
        {
            OnlyOn = "mysql",
        },
        new(MadeNullable, "made nullable", Stop<Customer>(m => AlterBio(m, nullable: true))),
        new(GivenDefault, "given a default", Stop<Customer>(m => AlterBio(m, defaultValue: ""))),
        new("GivenDefaultWithoutLimit", "given a default, a text without a limit",
            Stop<Article>(m => m.AlterColumn<string>("Body", "articles", nullable: false, defaultValue: "", oldClrType: typeof(string)))),
        new("GivenDefaultSqlWithoutLimit", "the same with `defaultValueSql: \"('')\"`",
            Stop<Article>(m => m.AlterColumn<string>("Body", "articles", nullable: false, defaultValueSql: "('')", oldClrType: typeof(string))))
        {
            OnlyOn = "mysql",
        },
        new(DefaultFromAddColumn, "left as it is; `AddColumn` gave it a default earlier",
            Stop<Customer>(_ => { }) with { Before = AddBioAgain }),
        new(AlteredAfterDefault, "left as it is; `AddColumn` gave it a default, and a later `AlterColumn` does not repeat it",
            Stop<Customer>(_ => { }) with
            {
                Before = m =>
                {
                    AddBioAgain(m);
                    m.AlterColumn<string>("Bio", "customers", maxLength: 200, nullable: false, oldClrType: typeof(string), oldMaxLength: 100);
                },
            }),
        new(UniqueIndexKept, "given a default; its unique index stays",
            Stop<Voucher>(GiveCodeDefault)),
        new(UniqueIndexDropped, "given a default; its unique index is dropped",
            Stop<Voucher>(m =>
            {
                m.DropIndex("IX_vouchers_Code", "vouchers");
                GiveCodeDefault(m);
            })),
        new(ForeignKeyKept, "a foreign key, given a default that no parent has",
            Stop<Order>(m => GiveCountryDefault(m, 0))),
        new(ForeignKeyDropped, "the same, and the foreign key is dropped",
            Stop<Order>(m =>
            {
                m.DropForeignKey("FK_orders_countries_CountryId", "orders");
                GiveCountryDefault(m, 0);
            })),
        new(ForeignKeyWithExistingParent, "a foreign key, given the id of an existing parent as default",
            Stop<Order>(m => GiveCountryDefault(m, Country.Existing))),
        new("EnumGivenEmptyDefault", "an enum stored as text, given an empty default",
            Stop<Account>(m => GiveLevelDefault(m, ""))),
        new("EnumGivenMember", "an enum stored as text, given the name of a member as default",
            Stop<Account>(m => GiveLevelDefault(m, nameof(Level.Basic)))),
        new(DroppedAtOnce, "dropped in the same release", Stop<Customer>(m => m.DropColumn("Bio", "customers"))),
        new(TwoReleases, "given a default, dropped in the next release",
            Stop<Customer>(m => AlterBio(m, defaultValue: "")),
            new Release(AppVersion.Without<Customer>(), AppVersion.Without<Customer>(), m => m.DropColumn("Bio", "customers"))),
    ];

    public static IEnumerable<DeploymentScenario> For(string engine) =>
        All.Where(scenario => scenario.OnlyOn is null || scenario.OnlyOn == engine);

    private static Release Stop<TEntity>(Action<MigrationBuilder> up) where TEntity : class, IRow, new() =>
        new(AppVersion.With<TEntity>(), AppVersion.Without<TEntity>(), up);

    private static void AlterBio(MigrationBuilder migration, bool nullable = false, string? defaultValue = null) =>
        migration.AlterColumn<string>(
            "Bio", "customers", maxLength: 100, nullable: nullable, defaultValue: defaultValue, oldClrType: typeof(string), oldMaxLength: 100);

    /// <summary>What EF Core generates for a new required property.</summary>
    private static void AddBioAgain(MigrationBuilder migration)
    {
        migration.DropColumn("Bio", "customers");
        migration.AddColumn<string>("Bio", "customers", maxLength: 100, nullable: false, defaultValue: "");
    }

    private static void GiveCodeDefault(MigrationBuilder migration) =>
        migration.AlterColumn<string>(
            "Code", "vouchers", maxLength: 100, nullable: false, defaultValue: "", oldClrType: typeof(string), oldMaxLength: 100);

    private static void GiveCountryDefault(MigrationBuilder migration, int id) =>
        migration.AlterColumn<int>("CountryId", "orders", nullable: false, defaultValue: id, oldClrType: typeof(int));

    private static void GiveLevelDefault(MigrationBuilder migration, string value) =>
        migration.AlterColumn<string>(
            "Level", "accounts", maxLength: 20, nullable: false, defaultValue: value, oldClrType: typeof(string), oldMaxLength: 20);
}

/// <param name="Old">The version that is running.</param>
/// <param name="New">The version that is deployed.</param>
/// <param name="Up">Its migration.</param>
public sealed record Release(AppVersion Old, AppVersion New, Action<MigrationBuilder> Up)
{
    /// <summary>Migrations that ran long ago.</summary>
    public Action<MigrationBuilder> Before { get; init; } = _ => { };
}

/// <summary>A version of an application, as far as it uses one table.</summary>
/// <param name="Write">Adds the row with this id.</param>
/// <param name="Read">Ids of the rows it gets when it asks for all of them, with their parents.</param>
public sealed record AppVersion(
    Func<DbContextOptions, DbContext> Create, Action<DbContext, int> Write, Func<DbContext, IReadOnlyList<int>> Read)
{
    /// <summary>The version that uses the column.</summary>
    public static AppVersion With<TEntity>() where TEntity : class, IRow, new() => new(
        options => new WithColumnContext<TEntity>(options),
        (context, id) => Add(context, new TEntity { Id = id }),
        context => Ids(context.Set<TEntity>()));

    /// <summary>The version that does not know the column.</summary>
    public static AppVersion Without<TEntity>() where TEntity : class, IRow, new() => new(
        options => new WithoutColumnContext<TEntity>(options),
        (context, id) => Add(context, new Remainder<TEntity> { Id = id }),
        context => Ids(context.Set<Remainder<TEntity>>()));

    private static void Add(DbContext context, object row)
    {
        context.Add(row);
        context.SaveChanges();
    }

    private static IReadOnlyList<int> Ids(IQueryable<IHasId> rows) => [.. rows.AsEnumerable().Select(row => row.Id).Order()];
}

public interface IHasId
{
    int Id { get; }
}

public interface IRow : IHasId
{
    new int Id { get; init; }
}

public sealed class WithColumnContext<TEntity>(DbContextOptions options) : DbContext(options) where TEntity : class
{
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<TEntity>();
        if (typeof(TEntity) == typeof(Account))
            modelBuilder.Entity<Account>().Property(account => account.Level).HasConversion<string>().HasMaxLength(20);
        if (typeof(TEntity) == typeof(Order))
        {
            modelBuilder.Entity<Country>().HasData(new Country { Id = Country.Existing });
            modelBuilder.Entity<Order>().Navigation(order => order.Country).AutoInclude();
        }
    }
}

public sealed class WithoutColumnContext<TEntity>(DbContextOptions options) : DbContext(options) where TEntity : class
{
    protected override void OnModelCreating(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<Remainder<TEntity>>().ToTable(
            ((TableAttribute)Attribute.GetCustomAttribute(typeof(TEntity), typeof(TableAttribute))!).Name);
}

/// <summary>What the new version still maps: the key.</summary>
public sealed class Remainder<TEntity> : IHasId
{
    [DatabaseGenerated(DatabaseGeneratedOption.None)]
    public int Id { get; init; }
}

[Table("customers")]
public sealed class Customer : IRow
{
    [DatabaseGenerated(DatabaseGeneratedOption.None)]
    public int Id { get; init; }

    [MaxLength(100)]
    public string Bio { get; init; } = "text";
}

[Table("articles")]
public sealed class Article : IRow
{
    [DatabaseGenerated(DatabaseGeneratedOption.None)]
    public int Id { get; init; }

    public string Body { get; init; } = "text";
}

[Table("vouchers"), Index(nameof(Code), IsUnique = true)]
public sealed class Voucher : IRow
{
    [DatabaseGenerated(DatabaseGeneratedOption.None)]
    public int Id { get; init; }

    [MaxLength(100)]
    public string Code { get; init; } = Guid.NewGuid().ToString();
}

[Table("countries")]
public sealed class Country
{
    public const int Existing = 1;

    [DatabaseGenerated(DatabaseGeneratedOption.None)]
    public int Id { get; init; }
}

[Table("orders")]
public sealed class Order : IRow
{
    [DatabaseGenerated(DatabaseGeneratedOption.None)]
    public int Id { get; init; }

    public int CountryId { get; init; } = Country.Existing;

    public Country? Country { get; init; }
}

public enum Level
{
    Basic,
    Premium,
}

[Table("accounts")]
public sealed class Account : IRow
{
    [DatabaseGenerated(DatabaseGeneratedOption.None)]
    public int Id { get; init; }

    public Level Level { get; init; } = Level.Premium;
}
