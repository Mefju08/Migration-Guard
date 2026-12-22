using System.Text;

namespace MigrationGuard.Tool.Tests;

/// <summary>Holds what a reader gets when the text goes through a stream with this encoding.</summary>
internal sealed class EncodedWriter(Encoding encoding) : StringWriter
{
    /// <summary>The code page of a Windows console in the United States. It has no fullwidth characters, and .NET writes
    /// "#" and ":" for them, as Windows does.</summary>
    public static Encoding CodePage437 { get; } = CodePagesEncodingProvider.Instance.GetEncoding(437)!;

    public override Encoding Encoding => encoding;

    public override string ToString() => encoding.GetString(encoding.GetBytes(base.ToString()));
}
