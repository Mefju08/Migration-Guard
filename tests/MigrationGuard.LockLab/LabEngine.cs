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
/// <param name="Profile">What the rules know about a major version of the server and the EF Core provider with this name.</param>
/// <param name="CommitsEachStatement">DDL ends the transaction, so every statement is a step of its own.</param>
public sealed record LabEngine(
    string Name,
    string DisplayName,
    IReadOnlyList<string> Versions,
    IReadOnlyList<LabCase> Cases,
    Func<int, string, ProviderProfile> Profile,
    Func<string, DbContextOptions> Options,
    Func<string, Task<Lab>> StartLab,
    string Method,
    bool CommitsEachStatement)
{
    /// <summary>Versions their vendor supports when the tool is released; for MySQL, the LTS ones.</summary>
    public static LabEngine PostgreSql { get; } = new(
        "postgresql", "PostgreSQL", ["15", "16", "17", "18", "19"], PostgreSqlCases.All,
        (version, _) => DbProvider.PostgreSql(version),
        _ => new DbContextOptionsBuilder().UseNpgsql("Host=unused").Options,
        async version => await PostgreSqlLab.StartAsync(version), PostgreSqlLab.Method, CommitsEachStatement: false);

    public static LabEngine MySql { get; } = new(
        "mysql", "MySQL", ["8.4", "9.7"], MySqlCases.All,
        (version, provider) => new MySqlProfile(version, provider),
        version => new DbContextOptionsBuilder()
            .UseMySql("Server=unused", new MySqlServerVersion(System.Version.Parse(version))).Options,
        async version => await MySqlLab.StartAsync(version), MySqlLab.Method, CommitsEachStatement: true);

    public static IReadOnlyList<LabEngine> All { get; } = [PostgreSql, MySql];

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

    public static int MajorOf(string version) => int.Parse(version.Split('.')[0]);

    public IEnumerable<LabCase> CasesFor(string version) => Cases.Where(c => c.AppliesTo(MajorOf(version)));

    /// <summary>Without the organizational advices, which have nothing to measure.</summary>
    public IEnumerable<LabCase> MeasuredCasesFor(string version) =>
        CasesFor(version).Where(c => c.Advice != AdviceKind.Organizational);

    public Assembly ProviderAssembly(string version)
    {
        using var context = new DbContext(Options(version));
        return Assembly.Load(context.Database.ProviderName!);
    }

    /// <summary>The SQL a case runs on this version, from the generator of the provider this build references.</summary>
    public IReadOnlyList<IReadOnlyList<SqlStep>> GenerateSql(LabCase labCase, string version)
    {
        using var context = new DbContext(Options(version));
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
