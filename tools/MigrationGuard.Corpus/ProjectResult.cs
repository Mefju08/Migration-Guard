using System.Text.Json;
using System.Text.Json.Serialization;
using MigrationGuard.Core;

namespace MigrationGuard.Corpus;

/// <summary>
/// What leaves the sandbox for one project of the corpus. It has no SQL, no messages and no names of tables or
/// columns, because those are other people's code (docs/plans/evidence/PLAN.md, decision 3).
/// </summary>
internal sealed record ProjectResult(int Version, IReadOnlyList<ContextResult> Contexts)
{
    public const int CurrentVersion = 1;
}

/// <summary>One DbContext, analyzed for one database.</summary>
/// <param name="EfCore">The EF Core version the migrations were compiled against.</param>
/// <param name="Provider">The version of the provider package, when the migrations use one of its types.</param>
/// <param name="NeedsAspNetCore">The released tool cannot read this context: it runs without the ASP.NET Core
/// runtime, which the project needs. The runner added it.</param>
/// <param name="Errors">Why some or all migrations could not be read, without the text of other people's code.</param>
/// <param name="Unreadable">The migrations that could not be read.</param>
/// <param name="FindingsWithLargeTables">The findings when every table is configured as large. MC0008 and MC0011
/// report nothing otherwise.</param>
internal sealed record ContextResult(
    string Context,
    string Engine,
    string? EfCore,
    string? Provider,
    bool NeedsAspNetCore,
    IReadOnlyList<string> Errors,
    IReadOnlyList<string> Unreadable,
    IReadOnlyList<MigrationResult> Migrations,
    IReadOnlyList<Finding> Findings,
    IReadOnlyList<Finding> FindingsWithLargeTables);

/// <param name="File">Relative to the root of the project's repository, or null when the symbols do not say.</param>
/// <param name="Operations">The kinds of the <c>Up</c> operations, in order.</param>
/// <param name="UnanalyzedSql">How many of the operations are raw SQL that MC0010 reports.</param>
internal sealed record MigrationResult(string Id, string? File, IReadOnlyList<string> Operations, int UnanalyzedSql);

/// <param name="Operation">The index in <see cref="MigrationResult.Operations"/>, or null when the rule does not
/// point at an operation.</param>
internal sealed record Finding(string Rule, Severity Severity, string Migration, int? Operation, string? File, int? Line);

internal static class CorpusJson
{
    /// <summary>Strict in both directions: a result is data from code we do not trust.</summary>
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        NumberHandling = JsonNumberHandling.Strict,
        PropertyNameCaseInsensitive = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
        AllowDuplicateProperties = false,
        Converters = { new JsonStringEnumConverter(namingPolicy: null, allowIntegerValues: false) },
    };
}
