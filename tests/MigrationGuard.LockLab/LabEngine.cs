using System.Reflection;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using MigrationGuard.Core;

namespace MigrationGuard.LockLab;

/// <summary>A database engine the lab knows: its supported versions, its cases, how EF Core talks to it and how it
/// is measured.</summary>
/// <param name="Profile">What the rules know about a server and the EF Core provider with this name.</param>
/// <param name="CommitsEachStatement">DDL ends the transaction, so every statement is a step of its own.</param>
public sealed record LabEngine(
    string Name,
    string DisplayName,
    IReadOnlyList<LabServer> Servers,
    IReadOnlyList<LabCase> Cases,
    Func<LabServer, string, ProviderProfile> Profile,
    Func<LabServer, DbContextOptions> Options,
    Func<LabServer, Task<Lab>> StartLab,
    string Method,
    bool CommitsEachStatement)
{
    /// <summary>Versions their vendor supports when the tool is released; for MySQL, the LTS ones.</summary>
    public static LabEngine PostgreSql { get; } = new(
        "postgresql", "PostgreSQL", [new("15"), new("16"), new("17"), new("18"), new("19")], PostgreSqlCases.All,
        (server, _) => DbProvider.PostgreSql(server.Major),
        _ => new DbContextOptionsBuilder().UseNpgsql("Host=unused").Options,
        async server => await PostgreSqlLab.StartAsync(server.Version), PostgreSqlLab.Method, CommitsEachStatement: false);

    public static LabEngine MySql { get; } = new(
        "mysql", "MySQL", [new("8.4"), new("9.7")], MySqlCases.All,
        (server, provider) => new MySqlProfile(server.Major, provider),
        server => new DbContextOptionsBuilder()
            .UseMySql("Server=unused", new MySqlServerVersion(System.Version.Parse(server.Version))).Options,
        async server => await MySqlLab.StartAsync(server.Version), MySqlLab.Method, CommitsEachStatement: true);

    public static LabEngine SqlServer { get; } = new(
        "sqlserver", "SQL Server",
        [
            .. from version in new[] { "2017", "2019", "2022", "2025" }
               from edition in SqlServerLab.Editions
               select new LabServer(version, edition),
        ],
        SqlServerCases.All,
        (server, _) => DbProvider.SqlServer(server.Major, Enum.Parse<SqlServerEdition>(server.Edition!, ignoreCase: true)),
        _ => new DbContextOptionsBuilder().UseSqlServer("Server=unused").Options,
        async server => await SqlServerLab.StartAsync(server), SqlServerLab.Method, CommitsEachStatement: false);

    public static IReadOnlyList<LabEngine> All { get; } = [PostgreSql, MySql, SqlServer];

    /// <summary>With an entry for every EF Core provider this build has; the one in <see cref="All"/> comes first.</summary>
    public static IReadOnlyList<LabEngine> WithEveryProvider { get; } =
    [
        .. All,
#if !NET11_0_OR_GREATER
        MySql with { Options = _ => new DbContextOptionsBuilder().UseMySQL("Server=unused").Options },
#endif
    ];

    public static LabEngine Find(string name) =>
        All.FirstOrDefault(engine => engine.Name == name)
        ?? throw new ArgumentException($"Unknown engine '{name}'; known: {string.Join(", ", All.Select(e => e.Name))}.");

    public static IReadOnlyList<LabEngine> WithEveryProviderOf(string name) =>
        [.. WithEveryProvider.Where(engine => engine.Name == Find(name).Name)];

    public LabServer Server(string name) =>
        Servers.FirstOrDefault(server => server.ToString() == name)
        ?? throw new ArgumentException($"The lab does not measure {DisplayName} '{name}'; known: {string.Join(", ", Servers)}.");

    public IEnumerable<LabCase> CasesFor(LabServer server) => Cases.Where(c => c.AppliesTo(server));

    /// <summary>Without the organizational advices, which have nothing to measure.</summary>
    public IEnumerable<LabCase> MeasuredCasesFor(LabServer server) =>
        CasesFor(server).Where(c => c.Advice != AdviceKind.Organizational);

    public Assembly ProviderAssembly(LabServer server)
    {
        using var context = new DbContext(Options(server));
        return Assembly.Load(context.Database.ProviderName!);
    }

    /// <summary>The SQL a case runs on this version, from the generator of the provider this build references.</summary>
    public IReadOnlyList<IReadOnlyList<SqlStep>> GenerateSql(LabCase labCase, LabServer server)
    {
        using var context = new DbContext(Options(server));
        return [.. labCase.Migrations.Select(migration => GenerateSql(migration, context))];
    }

    private IReadOnlyList<SqlStep> GenerateSql(LabMigration migration, DbContext context)
    {
        IReadOnlyList<MigrationOperation> operations = migration.Operations(context.Database.ProviderName);
        var handWritten = operations.OfType<SqlOperation>().Select(o => SqlText.OneLine(o.Sql)).ToHashSet();

        var steps = new List<SqlStep>();
        foreach (MigrationCommand command in context.GetService<IMigrationsSqlGenerator>().Generate(operations, TargetModel(migration, context)))
        {
            string text = SqlText.OneLine(command.CommandText);
            var statement = new LabStatement(text, handWritten.Contains(text), command.TransactionSuppressed);

            bool ownStep = command.TransactionSuppressed || CommitsEachStatement;
            if (!ownStep && steps.Count > 0 && !steps[^1].Statements[0].OutsideTransaction)
                steps[^1] = steps[^1] with { Statements = [.. steps[^1].Statements, statement] };
            else
                steps.Add(new SqlStep([statement], migration.Measured));
        }

        return steps;
    }

    private static IModel? TargetModel(LabMigration migration, DbContext context)
    {
        if (migration.TargetModel is null)
            return null;

        var builder = new ModelBuilder();
        migration.TargetModel(builder);
        return context.GetService<IModelRuntimeInitializer>().Initialize((IModel)builder.Model, designTime: true);
    }
}

/// <param name="Statements">Run in one transaction, unless the only one is outside of it.</param>
/// <param name="Measured">See <see cref="LabMigration.Measured"/>.</param>
public sealed record SqlStep(IReadOnlyList<LabStatement> Statements, bool Measured)
{
    public bool OutsideTransaction => Statements[0].OutsideTransaction;
}

public static class LabMigrationExtensions
{
    public static IReadOnlyList<MigrationOperation> Operations(this LabMigration migration, string? activeProvider)
    {
        var builder = new MigrationBuilder(activeProvider);
        migration.Up(builder);
        return builder.Operations;
    }
}
