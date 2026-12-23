using System.Data.Common;
using System.Reflection;
using DotNet.Testcontainers.Containers;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Storage;

namespace MigrationGuard.LockLab;

/// <summary>Runs the scenarios with two versions of an application on one throwaway server. The tables, the migrations and
/// the queries are those of EF Core; only the session of one scenario is set up by hand.</summary>
public static class DeploymentLab
{
    public static async Task<IReadOnlyList<DeploymentRun>> MeasureAsync(LabEngine engine, LabServer server)
    {
        (IContainer container, string connectionString) = await StartServerAsync(engine, server);
        await using (container)
            // Every scenario drops its database. The last value of a repeated setting counts.
            return [.. ProvidersFor(engine, server, connectionString + ";Database=deployments").Select(options => Run(engine, server, options))];
    }

    private static Task<(IContainer Container, string ConnectionString)> StartServerAsync(LabEngine engine, LabServer server) =>
        engine.Name switch
        {
            "postgresql" => PostgreSqlLab.StartServerAsync(server.Version),
            "mysql" => MySqlLab.StartServerAsync(server.Version),
            _ => SqlServerLab.StartServerAsync(server),
        };

    private static DbContextOptions[] ProvidersFor(LabEngine engine, LabServer server, string connectionString) => engine.Name switch
    {
        "postgresql" => [new DbContextOptionsBuilder().UseNpgsql(connectionString).Options],
        "mysql" =>
        [
            new DbContextOptionsBuilder().UseMySql(connectionString, new MySqlServerVersion(Version.Parse(server.Version))).Options,
#if !NET11_0_OR_GREATER
            new DbContextOptionsBuilder().UseMySQL(connectionString).Options,
#endif
        ],
        _ => [new DbContextOptionsBuilder().UseSqlServer(connectionString).Options],
    };

    private static DeploymentRun Run(LabEngine engine, LabServer server, DbContextOptions options)
    {
        ScenarioResult[] results =
        [
            .. DeploymentScenario.For(engine.Name).Select(scenario => Run(scenario, options)),
        ];

        using var context = new DbContext(options);
        DbConnection connection = context.Database.GetDbConnection();
        connection.Open();
        string provider = context.Database.ProviderName!;
        return new DeploymentRun(
            server.Version,
            connection.ServerVersion.Split(' ')[0],
            PackageVersion.Of(typeof(DbContext).Assembly),
            provider,
            PackageVersion.Of(Assembly.Load(provider)),
            results);
    }

    private static ScenarioResult Run(DeploymentScenario scenario, DbContextOptions options)
    {
        using (DbContext first = scenario.Releases[0].Old.Create(options))
        {
            first.Database.EnsureDeleted();
            first.Database.EnsureCreated();
        }

        int rows = 0;
        var releases = new List<ReleaseResult>();
        foreach (Release release in scenario.Releases)
        {
            Migrate(options, release.Before);
            Succeed(Write(release.Old));
            try
            {
                Migrate(options, release.Up);
            }
            catch (DbException ex)
            {
                return new ScenarioResult(scenario.Id, releases, Describe(ex));
            }

            // Two rows, because the first one can be the only one a unique index lets in.
            string first = Write(release.New);
            string newWrites = first == ReleaseResult.Works ? Write(release.New) : first;
            releases.Add(new ReleaseResult(
                newWrites, first == ReleaseResult.Works ? Read(release.Old) : null, Write(release.Old), Read(release.New)));
        }

        return new ScenarioResult(scenario.Id, releases);

        string Write(AppVersion version)
        {
            string result = Try(version, context => version.Write(context, rows + 1));
            if (result == ReleaseResult.Works)
                rows++;
            return result;
        }

        string Read(AppVersion version)
        {
            int found = 0;
            string result = Try(version, context => found = version.Read(context).Count);
            return result == ReleaseResult.Works && found < rows ? ReleaseResult.RowIsMissing : result;
        }

        string Try(AppVersion version, Action<DbContext> action)
        {
            using DbContext context = version.Create(options);
            context.Database.OpenConnection();
            if (scenario.SessionSql is not null)
                context.Database.ExecuteSqlRaw(scenario.SessionSql);
            try
            {
                action(context);
                return ReleaseResult.Works;
            }
            catch (Exception ex)
            {
                return Describe(ex is DbUpdateException { InnerException: { } inner } ? inner : ex);
            }
        }

        void Succeed(string result)
        {
            if (result != ReleaseResult.Works)
                throw new InvalidOperationException($"{scenario.Id}: the running version cannot write before the deployment: {result}");
        }
    }

    private static void Migrate(DbContextOptions options, Action<MigrationBuilder> up)
    {
        using var context = new DbContext(options);
        var builder = new MigrationBuilder(context.Database.ProviderName);
        up(builder);
        context.GetService<IMigrationCommandExecutor>().ExecuteNonQuery(
            context.GetService<IMigrationsSqlGenerator>().Generate(builder.Operations), context.GetService<IRelationalConnection>());
    }

    /// <summary>The number of the server, or the type of an exception that the client raised.</summary>
    private static string Describe(Exception error) => error switch
    {
        SqlException { Number: > 0 } sqlServer => $"error {sqlServer.Number}",
        // Both MySQL clients put it there.
        DbException when error.Data["Server Error Code"] is { } number => $"error {number}",
        DbException { SqlState: { } state } => $"error {state}",
        // A timeout or a lost connection says nothing about the scenario.
        DbException => throw new InvalidOperationException("The server did not answer.", error),
        _ => error.GetType().Name,
    };
}
