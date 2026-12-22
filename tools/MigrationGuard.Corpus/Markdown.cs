using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace MigrationGuard.Corpus;

/// <summary>The pieces the summary of a run and the report have in common.</summary>
internal static partial class Markdown
{
    public static bool IsSql(string kind) => kind == nameof(SqlOperation);

    public static void Row(StringBuilder page, params string[] cells) => page.Append("| ").AppendJoin(" | ", cells).Append(" |\n");

    /// <summary>As code, because GitHub turns even a bare host name into a link.</summary>
    public static string Code(string text) => $"`{text}`";

    /// <summary>A sentence that GitHub shows as it is written: <c>List&lt;int&gt;</c> is not a tag.</summary>
    public static string Text(string text) => SpecialCharacter().Replace(text.ReplaceLineEndings(" "), @"\$0");

    [GeneratedRegex(@"[\\`*_{}\[\]<>#|~&]")]
    private static partial Regex SpecialCharacter();

    public static string Codes(IReadOnlyList<string> texts) => texts.Count == 0 ? "-" : string.Join("<br>", texts.Select(Code));

    public static string Number(int number) => number.ToString(CultureInfo.InvariantCulture);

    public static string Share(int part, int all) => all == 0 ? "-" : Percent((double)part / all);

    public static string Percent(double share) => (100 * share).ToString("0.0", CultureInfo.InvariantCulture) + "%";
}
