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
    ];

    public AnalysisResult Analyze(
        IReadOnlyList<MigrationInfo> migrations,
        AnalysisContext ctx,
        AnalysisOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(migrations);
        ArgumentNullException.ThrowIfNull(ctx);
        options ??= new AnalysisOptions();

        var diagnostics = new List<Diagnostic>();

        foreach (MigrationInfo migration in migrations)
        {
            if (options.Baseline.Contains(migration.Id))
                continue;

            foreach (IMigrationRule rule in _rules)
            {
                if (IsDisabled(rule.Id, options.SeverityOverrides))
                    continue;

                foreach (Diagnostic diagnostic in rule.Analyze(migration, ctx))
                {
                    if (migration.IsSuppressed(diagnostic.RuleId))
                        continue;

                    Diagnostic effective = ApplySeverityOverride(diagnostic, options.SeverityOverrides);
                    if (effective.Severity == Severity.None)
                        continue;

                    diagnostics.Add(effective);
                }
            }
        }

        return new AnalysisResult(diagnostics);
    }

    /// <summary>A rule overridden to <see cref="Severity.None"/> is skipped without being run.</summary>
    private static bool IsDisabled(string ruleId, IReadOnlyDictionary<string, Severity> overrides) =>
        overrides.TryGetValue(ruleId, out Severity severity) && severity == Severity.None;

    private static Diagnostic ApplySeverityOverride(
        Diagnostic diagnostic,
        IReadOnlyDictionary<string, Severity> overrides) =>
        overrides.TryGetValue(diagnostic.RuleId, out Severity severity) && severity != diagnostic.Severity
            ? diagnostic with { Severity = severity }
            : diagnostic;
}
