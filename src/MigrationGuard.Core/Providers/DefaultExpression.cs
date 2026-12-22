namespace MigrationGuard.Core;

/// <summary>Reads the text of a column default, which the databases store and print in parentheses.</summary>
internal static class DefaultExpression
{
    public static string WithoutOuterParentheses(string expression)
    {
        string bare = expression.Trim();
        while (IsInParentheses(bare))
            bare = bare[1..^1].Trim();
        return bare;
    }

    /// <summary>True when the first parenthesis is closed by the last character: <c>(a)</c>, but not <c>(a) + (b)</c>.</summary>
    private static bool IsInParentheses(string text)
    {
        if (!text.StartsWith('('))
            return false;

        int depth = 0;
        bool quoted = false;
        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] == '\'')
                quoted = !quoted;
            else if (!quoted && text[i] == '(')
                depth++;
            else if (!quoted && text[i] == ')' && --depth == 0)
                return i == text.Length - 1;
        }

        return false;
    }
}
