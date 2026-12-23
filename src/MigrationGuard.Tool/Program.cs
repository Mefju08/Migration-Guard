using System.CommandLine;
using MigrationGuard.Tool;

var error = new LogWriter(Console.Error);

var assemblyOption = new Option<string>("--assembly")
{
    Description = "Path to the compiled assembly containing the migrations (e.g. bin/Debug/net10.0/MyApp.dll).",
};
var contextOption = new Option<string>("--context")
{
    Description = "Name of the DbContext to analyze (simple name or full name).",
};
var configOption = new Option<string?>("--config")
{
    Description = "Path to migrationguard.json (provider, largeTables, severity overrides, baseline).",
};
var formatOption = new Option<string>("--format")
{
    Description = "Output format: text (default), sarif, github, azure or markdown. github and azure are the text " +
                  "followed by the annotations of GitHub Actions or Azure Pipelines.",
    DefaultValueFactory = _ => "text",
};
var reportOption = new Option<string[]>("--report")
{
    Description = "Also write a report to a file, as <format>=<file>, e.g. sarif=migrationguard.sarif. Can be repeated. " +
                  "An existing file is replaced, or deleted when the run fails with exit code 2.",
};
var writeBaselineOption = new Option<string?>("--write-baseline")
{
    Description = "Write every discovered migration id to this baseline file and exit (adoption in an existing project).",
};
var baselineRefOption = new Option<string?>("--baseline-ref")
{
    Description = "Skip migrations already present on this git ref (e.g. origin/main). Runs git in the current directory.",
};
var releaseRefOption = new Option<string?>("--release-ref")
{
    Description = "Git tag or commit of the version that runs on the database. Dropped and renamed objects that it no longer " +
                  "uses are not reported (MC0001, MC0002), and its migrations are skipped. A branch such as origin/main fits only " +
                  "when every merge is deployed before the next one. Submodules are not searched. Runs git in the current directory.",
};

var root = new RootCommand("MigrationGuard — analyze EF Core migrations for production-dangerous operations.")
{
    assemblyOption,
    contextOption,
    configOption,
    formatOption,
    reportOption,
    writeBaselineOption,
    baselineRefOption,
    releaseRefOption,
};

root.SetAction(parseResult =>
{
    var options = new RunOptions
    {
        AssemblyPath = parseResult.GetValue(assemblyOption),
        ContextName = parseResult.GetValue(contextOption),
        ConfigPath = parseResult.GetValue(configOption),
        Format = parseResult.GetValue(formatOption) ?? "text",
        Reports = parseResult.GetValue(reportOption) ?? [],
        UseColor = !Console.IsOutputRedirected && Environment.GetEnvironmentVariable("NO_COLOR") is null,
        WriteBaselinePath = parseResult.GetValue(writeBaselineOption),
        BaselineRef = parseResult.GetValue(baselineRefOption),
        ReleaseRef = parseResult.GetValue(releaseRefOption),
    };

    // Before the second run, because that one may not even start.
    if (ToolRunner.PrepareReports(options, error) is null)
        return 2;

    return AspNetCoreRuntime.Rerun(options.AssemblyPath, args)
        ?? ToolRunner.Run(options, Console.Out, error);
});

ParseResult parseResult = root.Parse(args);

// A bad invocation (unknown/mistyped option, missing required value) is a tool failure (exit 2), not
// "Error-severity findings" (exit 1). System.CommandLine's default returns 1 for parse errors, which
// would collide with the documented exit-code contract, so handle them explicitly.
if (parseResult.Errors.Count > 0)
{
    foreach (var parseError in parseResult.Errors)
        error.WriteLine($"migration-check error: {parseError.Message}");
    return 2;
}

return parseResult.Invoke();
