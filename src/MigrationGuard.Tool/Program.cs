using System.CommandLine;
using MigrationGuard.Tool;

var assemblyOption = new Option<string>("--assembly")
{
    Description = "Path to the compiled assembly containing the migrations (e.g. bin/Debug/net8.0/MyApp.dll).",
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
    Description = "Output format: text (default) or sarif.",
    DefaultValueFactory = _ => "text",
};
var writeBaselineOption = new Option<string?>("--write-baseline")
{
    Description = "Write every discovered migration id to this baseline file and exit (adoption in an existing project).",
};

var root = new RootCommand("MigrationGuard — analyze EF Core migrations for production-dangerous operations.")
{
    assemblyOption,
    contextOption,
    configOption,
    formatOption,
    writeBaselineOption,
};

root.SetAction(parseResult =>
{
    var options = new RunOptions
    {
        AssemblyPath = parseResult.GetValue(assemblyOption),
        ContextName = parseResult.GetValue(contextOption),
        ConfigPath = parseResult.GetValue(configOption),
        Format = parseResult.GetValue(formatOption) ?? "text",
        UseColor = !Console.IsOutputRedirected && Environment.GetEnvironmentVariable("NO_COLOR") is null,
        WriteBaselinePath = parseResult.GetValue(writeBaselineOption),
    };

    return ToolRunner.Run(options, Console.Out, Console.Error);
});

return root.Parse(args).Invoke();
