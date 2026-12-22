using System.Text.RegularExpressions;

namespace MigrationGuard.Core;

/// <summary>
/// What a column default means for <c>ADD COLUMN</c> on PostgreSQL 11 and newer: an expression that is evaluated once
/// is stored in the catalog, a volatile one is computed for every row. The whole expression is compared with two closed
/// lists, each entry measured by the lock lab; this is no SQL parser (SPEC §8), so everything else is "possible".
/// </summary>
internal static partial class PgDefaultExpression
{
    public static RewriteRisk Rewrites(string expression)
    {
        string bare = WithoutOuterParentheses(expression);
        if (EvaluatedOnce().IsMatch(bare))
            return RewriteRisk.None;

        return Volatile().IsMatch(bare) ? RewriteRisk.Certain : RewriteRisk.Possible;
    }

    private static string WithoutOuterParentheses(string expression)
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

    // A literal with a quote inside is left out, and so is a cast to any other type: a domain can have a constraint
    // that PostgreSQL has to check for every row.
    [GeneratedRegex(
        """
        \A(
            (now\s*\(\s*\)|current_timestamp)(\s+at\s+time\s+zone\s+'utc')?
          | current_date
          | (transaction|statement)_timestamp\s*\(\s*\)
          | [+-]?[0-9]+(\.[0-9]+)?
          | true | false
          | '[^']*'(\s*::\s*(text|jsonb|uuid|date|timestamp|timestamptz|interval|numeric|(int|integer|text|uuid)\s*\[\s*\]))?
        )\z
        """,
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.IgnorePatternWhitespace)]
    private static partial Regex EvaluatedOnce();

    [GeneratedRegex(
        """
        \A(
            (clock_timestamp|gen_random_uuid|uuidv7|random)\s*\(\s*\)
          | nextval\s*\(\s*'[^']*'(\s*::\s*regclass)?\s*\)
        )\z
        """,
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.IgnorePatternWhitespace)]
    private static partial Regex Volatile();
}
