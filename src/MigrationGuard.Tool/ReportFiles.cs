using MigrationGuard.Core;

namespace MigrationGuard.Tool;

/// <summary>The files of <c>--report</c>. They exist only after an analysis that was complete, so that a pipeline which
/// uploads them cannot take an old or a partial one for the result (ADR-002).</summary>
internal sealed class ReportFiles
{
    private readonly IReadOnlyList<(string Format, string Path)> _files;

    private ReportFiles(IReadOnlyList<(string Format, string Path)> files) => _files = files;

    public int Count => _files.Count;

    /// <exception cref="ArgumentException">Nothing has been deleted or written yet.</exception>
    public static ReportFiles Parse(RunOptions options)
    {
        var files = new List<(string Format, string Path)>();
        // As the default file systems of the three platforms compare names.
        var paths = new HashSet<string>(OperatingSystem.IsLinux() ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase);
        string[] inputs = [.. new[] { options.AssemblyPath, options.ConfigPath }.OfType<string>().Where(p => p.Length > 0).Select(Path.GetFullPath)];
        foreach (string value in options.Reports)
        {
            string[] parts = value.Split('=', 2);
            if (parts.Length < 2 || string.IsNullOrWhiteSpace(parts[1]))
                throw new ArgumentException($"invalid --report '{value}' (expected <format>=<file>).");
            string format = ReportFormat.Find(parts[0])
                ?? throw new ArgumentException($"unknown --report format '{parts[0]}' (expected {ReportFormat.Names}).");
            string path = Path.GetFullPath(parts[1]);
            if (!paths.Add(path))
                throw new ArgumentException($"more than one --report writes to {path}.");
            if (inputs.Contains(path, paths.Comparer))
                throw new ArgumentException($"--report would replace {path}, which this run reads.");
            files.Add((format, path));
        }

        return new ReportFiles(files);
    }

    /// <summary>Not a device such as <c>/dev/stdout</c>: in a container that runs as root, deleting it would work.</summary>
    internal IEnumerable<string> Deletable => _files.Select(file => file.Path)
        .Where(path => !path.StartsWith("/dev/", StringComparison.Ordinal));

    public void Delete()
    {
        foreach (string path in Deletable.Where(File.Exists))
            File.Delete(path);
    }

    public void Write(AnalysisResult result)
    {
        try
        {
            foreach ((string format, string path) in _files)
            {
                using StreamWriter file = File.CreateText(path);
                ReportFormat.Write(format, file, result, failures: [], useColor: false);
            }
        }
        catch
        {
            Delete();
            throw;
        }
    }

    public bool Has(string format) => _files.Any(file => file.Format == format);
}
