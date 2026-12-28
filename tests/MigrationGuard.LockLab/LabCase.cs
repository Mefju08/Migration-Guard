using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations;

namespace MigrationGuard.LockLab;

/// <summary>What a case is compared with.</summary>
public enum CaseRole
{
    /// <summary>An operation EF Core generates: the rule reports it or stays silent, and the measurement says
    /// whether that is right.</summary>
    Operation,

    /// <summary>The safe alternative a rule prints: the measurement says whether it keeps its promise.</summary>
    Advice,

    /// <summary>Measured to explain a rule or an advice; nothing is compared.</summary>
    Reference,
}

/// <summary>What an advice promises.</summary>
public enum AdviceKind
{
    /// <summary>The steps are free of what the rule warns about.</summary>
    Avoids,

    /// <summary>The first step is light; a later one still pays the price, at a time the user picks.</summary>
    MovesCost,

    /// <summary>A way of working (batches, a maintenance window, two releases), so there is nothing to measure.</summary>
    Organizational,
}

/// <summary>One migration of a case. The provider's own SQL generator turns it into SQL.</summary>
/// <param name="Up">The operations.</param>
/// <param name="Measured">False for work the user does outside migrations, e.g. a backfill, and for an earlier migration:
/// it is executed so that the next migration finds the right data and schema, but not measured.</param>
/// <param name="TargetModel">The model after the migration, like in its designer file, for the rare case where
/// the provider's SQL depends on it.</param>
public sealed record LabMigration(
    Action<MigrationBuilder> Up, bool Measured = true, Action<ModelBuilder>? TargetModel = null);

/// <summary>A condition outside the migration that can change the result; every variant is measured.</summary>
/// <param name="Name">Shown in the results, e.g. <c>TimeZone=UTC</c>.</param>
/// <param name="Sql">Run on the connection of the measured step, before it. PostgreSQL only.</param>
public sealed record LabVariant(string Name, string Sql);

/// <summary>A column named <c>value</c> that <c>orders</c> has only in this case. SQL Server only.</summary>
/// <param name="Type">Its store type.</param>
/// <param name="Value">An expression for its value in row <c>n</c>.</param>
public sealed record LabColumn(string Type, string Value);

/// <summary>One thing the lab measures on one engine.</summary>
public sealed record LabCase(string Id, string Title, CaseRole Role, params LabMigration[] Migrations)
{
    public string RuleId => Id[..6].ToUpperInvariant();

    public AdviceKind? Advice { get; init; }

    /// <summary>The words of the rule's safe alternative this case measures. A test looks for them in what the
    /// rule prints, so a reworded advice cannot keep an old measurement.</summary>
    public string? AdviceQuote { get; init; }

    /// <summary>Number of the error the rule says this advice ends with on some servers.</summary>
    public string? AnnouncedError { get; init; }

    public IReadOnlyList<LabVariant> Variants { get; init; } = [];

    /// <summary>A query of the application version that is still running during the deploy.</summary>
    public string? PreviousVersionQuery { get; init; }

    public LabColumn? ExtraColumn { get; init; }

    /// <summary>The engine has no way to do it without a short lock, so the lock alone is no reason to report it.</summary>
    public bool HasNoLighterWay { get; init; }

    /// <summary>First major version of the server that has the feature.</summary>
    public int MinServerMajor { get; init; }

    /// <summary>First server version the case no longer applies to.</summary>
    public int MaxServerMajorExclusive { get; init; } = int.MaxValue;

    public bool AppliesTo(LabServer server) => server.Major >= MinServerMajor && server.Major < MaxServerMajorExclusive;

    public static LabCase Operation(string id, string title, Action<MigrationBuilder> up) =>
        new(id, title, CaseRole.Operation, new LabMigration(up));

    public static LabCase Reference(string id, string title, params Action<MigrationBuilder>[] migrations) =>
        new(id, title, CaseRole.Reference, [.. migrations.Select(up => new LabMigration(up))]);

    public static LabCase Avoids(string id, string title, string quote, params Action<MigrationBuilder>[] migrations) =>
        new(id, title, CaseRole.Advice, [.. migrations.Select(up => new LabMigration(up))])
        {
            Advice = AdviceKind.Avoids,
            AdviceQuote = quote,
        };

    public static LabCase MovesCost(string id, string title, string quote, params Action<MigrationBuilder>[] migrations) =>
        Avoids(id, title, quote, migrations) with { Advice = AdviceKind.MovesCost };

    public static LabCase Organizational(string id, string title, string quote) =>
        Avoids(id, title, quote) with { Advice = AdviceKind.Organizational };

    /// <summary>Fills the column an advice added, which is not measured.</summary>
    internal static readonly LabMigration Backfill =
        new(b => b.Sql("UPDATE orders SET extra = id"), Measured: false);

    internal static void SetNotNull(MigrationBuilder b, string table, string column, string type) =>
        b.AlterColumn<string>(column, table, type, nullable: false, oldClrType: typeof(string), oldType: type, oldNullable: true);

    /// <summary>The same with the <c>defaultValue</c> that <c>migrations add</c> writes: EF Core first updates the rows
    /// that have no value.</summary>
    internal static void SetNotNullWithDefault(MigrationBuilder b, string table, string column, string type) =>
        b.AlterColumn<string>(column, table, type, nullable: false, defaultValue: "",
            oldClrType: typeof(string), oldType: type, oldNullable: true);

    /// <summary>A migration that does what an earlier one did, which happens after a merge of two branches.</summary>
    internal static LabCase Repeated(string id, string title, Action<MigrationBuilder> up) =>
        new(id, title, CaseRole.Operation, new LabMigration(up, Measured: false), new LabMigration(up));

    internal static void AddForeignKey(MigrationBuilder b, string table, string column) =>
        b.AddForeignKey($"fk_{table}_customers", table, column, "customers", principalColumn: "id");
}
