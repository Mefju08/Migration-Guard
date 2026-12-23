using System.Text;
using System.Text.RegularExpressions;

namespace MigrationGuard.Tool;

/// <summary>
/// Writes text to a log that a CI agent reads. GitHub Actions and Azure Pipelines look for commands in everything a step
/// prints, and names in the report come from the analyzed assembly, so whatever they would take for a command is written
/// in another way. Commands of the tool itself go past this writer.
/// </summary>
internal sealed partial class LogWriter(TextWriter inner) : TextWriter
{
    // A command can be spread over several calls, but not over several lines.
    private readonly StringBuilder _line = new();

    public override Encoding Encoding => inner.Encoding;

    public override void Write(char value)
    {
        _line.Append(value);
        if (value == '\n')
            WriteBuffered();
    }

    public override void Flush()
    {
        WriteBuffered();
        inner.Flush();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            Flush();
        base.Dispose(disposing);
    }

    private void WriteBuffered()
    {
        inner.Write(Escape(_line.ToString(), inner.Encoding));
        _line.Clear();
    }

    /// <summary>The escapes are the ones JSON has for the same characters, so they stay readable.</summary>
    /// <param name="encoding">Of the stream that the text goes to.</param>
    public static string Escape(string text, Encoding encoding) =>
        LineStart().Replace(BracketedCommand().Replace(AsRead(text, encoding), @"\u0023"), @"$1\u003A");

    /// <summary>The text as it comes out of a stream with this encoding. The code page of a Windows console has no
    /// fullwidth characters, for example, and .NET writes "#", ":" or "&lt;" for them.</summary>
    public static string AsRead(string text, Encoding encoding) => encoding.GetString(encoding.GetBytes(text));

    /// <summary>The second <c>#</c> of <c>##[</c> or <c>##vso</c>, which both agents find anywhere in a line.</summary>
    [GeneratedRegex(@"(?<=#)#(?=\[|vso)", RegexOptions.CultureInvariant)]
    private static partial Regex BracketedCommand();

    /// <summary>The second colon of <c>::</c> at the start of a line. GitHub skips white space before it.</summary>
    [GeneratedRegex(@"((?:\A|[\r\n])[^\S\r\n]*:):", RegexOptions.CultureInvariant)]
    private static partial Regex LineStart();
}
