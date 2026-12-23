namespace MigrationGuard.Tool;

/// <summary>Parsed CLI inputs for one analysis run.</summary>
internal sealed class RunOptions
{
    public required string? AssemblyPath { get; init; }
    public required string? ContextName { get; init; }
    public string? ConfigPath { get; init; }
    public string Format { get; init; } = "text";

    /// <summary>Files to write besides the output, each as <c>format=path</c>.</summary>
    public IReadOnlyList<string> Reports { get; init; } = [];

    public bool UseColor { get; init; }

    /// <summary>When set, write a baseline file with every discovered migration id and exit (no analysis).</summary>
    public string? WriteBaselinePath { get; init; }

    /// <summary>When set, migrations already present on this git ref are skipped like baselined ones.</summary>
    public string? BaselineRef { get; init; }

    /// <summary>When set, dropped and renamed objects are compared with the release on this git ref, and its migrations
    /// are skipped like baselined ones.</summary>
    public string? ReleaseRef { get; init; }

    /// <summary>Limit for reading the sources of the release; overridable only so tests can exceed it.</summary>
    public TimeSpan? SourceSearchTimeout { get; init; }

    /// <summary>Where git runs for <see cref="BaselineRef"/> and <see cref="ReleaseRef"/>, and where the search for the
    /// repository root that source paths are relative to starts. Overridable only so tests can point at a
    /// temporary repository without changing the process-wide current directory.</summary>
    public string WorkingDirectory { get; init; } = Environment.CurrentDirectory;

    /// <summary>The <c>PATH</c> value git is looked up in; overridable for the same reason.</summary>
    public string? GitSearchPath { get; init; } = Environment.GetEnvironmentVariable("PATH");
}
