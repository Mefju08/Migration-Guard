namespace MigrationGuard.Core.Release;

/// <summary>Looks for the name of a database object in text that is not parsed (docs/SPEC.md §8).</summary>
internal static class WholeWords
{
    public static bool Contains(string text, string name) => IndexOf(text, name, 0) >= 0;

    /// <summary>Index of the name as a whole word, ignoring case, or -1.</summary>
    public static int IndexOf(string text, string name, int startIndex)
    {
        for (int index = Next(startIndex); index >= 0; index = Next(index + 1))
        {
            if (!IsWordCharacter(index - 1) && !IsWordCharacter(index + name.Length))
                return index;
        }

        return -1;

        int Next(int start) => text.IndexOf(name, start, StringComparison.OrdinalIgnoreCase);

        bool IsWordCharacter(int index) =>
            index >= 0 && index < text.Length && (char.IsLetterOrDigit(text[index]) || text[index] == '_');
    }
}
