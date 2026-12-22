using System.Text;

namespace MigrationGuard.Core.Release;

internal static class SourceText
{
    /// <summary>
    /// Every way the content may read as text: in the encoding its byte order mark names, or in UTF-8. Without the mark
    /// UTF-16 shows only in the zero bytes it has between Latin letters. The texts are made one at a time, because a
    /// large file takes much memory.
    /// </summary>
    public static IEnumerable<string> Candidates(byte[] content)
    {
        using (var reader = new StreamReader(new MemoryStream(content), Encoding.UTF8, detectEncodingFromByteOrderMarks: true))
        {
            string text = reader.ReadToEnd();
            yield return text;
            if (!text.Contains('\0'))
                yield break;
        }

        yield return Encoding.Unicode.GetString(content);
        yield return Encoding.BigEndianUnicode.GetString(content);
    }
}
