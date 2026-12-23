using MigrationGuard.Core.Release;

namespace MigrationGuard.Core;

/// <summary>
/// The analysis engine. Runs each rule over each migration, drops diagnostics suppressed by
/// <c>[SafeToRun]</c>, skips baseline migrations, and applies per-rule severity overrides. Pure and
/// synchronous — there is no I/O in analysis (SPEC §8).
/// </summary>
public sealed class MigrationAnalyzer
{
    private readonly IReadOnlyList<IMigrationRule> _rules;

    public MigrationAnalyzer(IEnumerable<IMigrationRule> rules)
    {
        ArgumentNullException.ThrowIfNull(rules);
        _rules = rules.ToArray();
    }

    /// <summary>Analyzer wired with every built-in rule.</summary>
    public static MigrationAnalyzer CreateDefault() => new(DefaultRules());

    /// <summary>The built-in rule set, in id order.</summary>
    public static IReadOnlyList<IMigrationRule> DefaultRules() =>
    [
        new DropColumnOrTableRule(),   // MC0001
        new RenameRule(),              // MC0002
        new CreateIndexRule(),         // MC0003
        new SetNotNullRule(),          // MC0004
        new AlterColumnTypeRule(),     // MC0005
        new AddForeignKeyRule(),       // MC0006
        new DataAndSchemaRule(),       // MC0007
        new LockTimeoutRule(),         // MC0008
        new IrreversibleDownRule(),    // MC0009
        new RawSqlRule(),              // MC0010
        new AddNotNullColumnRule(),    // MC0011
        new AddCheckConstraintRule(),  // MC0012
        new AddGeneratedColumnRule(),  // MC0013
        new AddIdentityColumnRule(),   // MC0014
        new AddUniqueConstraintRule(), // MC0015
        new JsonColumnRule(),          // MC0016
        new WideIndexRule(),           // MC0017
        new DropIndexRule(),           // MC0018
        new RequiredColumnLeftBehindRule(), // MC0019
    ];

    public AnalysisResult Analyze(
        IReadOnlyList<MigrationInfo> migrations,
        AnalysisContext ctx,
        AnalysisOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(migrations);
        ArgumentNullException.ThrowIfNull(ctx);
        options ??= new AnalysisOptions();
        ReleaseContext? release = ctx.Release;
        ILookup<bool, MigrationInfo> isReleased = migrations.ToLookup(migration => release?.MigrationIds.Contains(migration.Id) == true);
        MigrationInfo[] unreleased = [.. isReleased[false]];
        ILookup<bool, MigrationInfo> isSkipped = unreleased.ToLookup(migration => options.Baseline.Contains(migration.Id));
        MigrationInfo[] pending = [.. isSkipped[false]];
        // The database has the skipped ones already, also one with a later timestamp that another branch brought. A release
        // says exactly which ones it has; the others are deployed with the next one, also when the baseline skips them.
        ctx = ctx.WithHistory(release is null ? [.. isSkipped[true], .. pending] : [.. isReleased[true], .. unreleased]);
        if (release is not null)
            ctx = ctx.ForDeploymentOf(unreleased);
        else if (options.DeployedTogether)
            ctx = ctx.ForDeploymentOf(pending);

        var diagnostics = new List<Diagnostic>();
        var suppressed = new List<SuppressedDiagnostic>();
        var unused = new List<Diagnostic>();
        var notes = new List<string>([.. options.Notes, .. release?.Notes ?? [], .. ctx.LeftBehind?.Notes ?? []]);
        int operations = 0;
        int unanalyzedSql = 0;

        foreach (MigrationInfo migration in pending)
        {
            operations += migration.UpOperations.Count;
            unanalyzedSql += migration.UpOperations.Count(op => Ops.IsUnanalyzedSql(op, migration, ctx));
            notes.AddRange(BlankReasonNotes(migration));

            foreach (IMigrationRule rule in _rules)
            {
                if (IsDisabled(rule.Id, options.SeverityOverrides))
                    continue;

                foreach (Diagnostic found in rule.Analyze(migration, ctx))
                {
                    Diagnostic diagnostic = found with
                    {
                        Location = found.Location ?? migration.Location,
                        SafeAlternative = MigrationTransactions.CompleteAdvice(found.SafeAlternative, found.RuleId, migration, ctx.Provider),
                    };
                    if (diagnostic.Release == ReleaseVerdict.NotUsed)
                    {
                        unused.Add(diagnostic);
                        continue;
                    }

                    if (migration.FindSuppression(diagnostic.RuleId) is { } suppression)
                    {
                        suppressed.Add(new SuppressedDiagnostic(diagnostic, suppression.Reason));
                        continue;
                    }

                    Diagnostic effective = ApplySeverityOverride(diagnostic, options.SeverityOverrides);
                    if (effective.Severity == Severity.None)
                        continue;

                    diagnostics.Add(effective);
                }
            }
        }

        if (ctx.Provider is UnknownProviderProfile)
            notes.Add(
                "provider not configured — provider-specific rules did not run. Set it to enable them: " +
                "o.Provider = DbProvider.PostgreSql(17) / DbProvider.SqlServer(2022), or \"provider\" in migrationguard.json.");

        return new AnalysisResult(diagnostics, suppressed, pending.Length, migrations.Count - pending.Length, notes, operations, unanalyzedSql)
        {
            Release = release is null ? null : new ReleaseComparison(release.Ref, release.ShortSha, unused),
        };
    }

    /// <summary>One note per rule whose <c>[SafeToRun]</c> has no reason — also when the rule found nothing,
    /// so the ineffective attribute is noticed before it is needed.</summary>
    private static IEnumerable<string> BlankReasonNotes(MigrationInfo migration) =>
        migration.Suppressions
            .Where(s => !s.HasReason)
            .Select(s => s.RuleId)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(ruleId =>
                $"[SafeToRun] for {ruleId} on {migration.Id} has no reason, so it suppresses nothing — " +
                "say why the operation is safe, or remove the attribute.");

    /// <summary>A rule overridden to <see cref="Severity.None"/> is skipped without being run.</summary>
    private static bool IsDisabled(string ruleId, IReadOnlyDictionary<string, Severity> overrides) =>
        overrides.TryGetValue(ruleId, out Severity severity) && severity == Severity.None;

    private static Diagnostic ApplySeverityOverride(
        Diagnostic diagnostic,
        IReadOnlyDictionary<string, Severity> overrides)
    {
        if (!overrides.TryGetValue(diagnostic.RuleId, out Severity severity))
            return diagnostic;

        // The setting is for the rule; a doubt about one operation can only lower it (ADR-007).
        return diagnostic.Release == ReleaseVerdict.Unconfirmed && severity > diagnostic.Severity
            ? diagnostic
            : diagnostic with { Severity = severity };
    }
}
