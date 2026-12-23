namespace MigrationGuard.Core;

/// <summary>The release that the migrations were compared with (ADR-007).</summary>
/// <param name="Ref">The git ref as the caller named it.</param>
/// <param name="Commit">Abbreviated SHA of its commit.</param>
/// <param name="Unused">Operations that are not findings because the release does not use their object
/// (<see cref="ReleaseVerdict.NotUsed"/>). Their severity is <see cref="Severity.None"/>.</param>
public sealed record ReleaseComparison(string Ref, string Commit, IReadOnlyList<Diagnostic> Unused)
{
    /// <summary>What the comparison cannot know; every report has it next to <see cref="Unused"/>.</summary>
    internal const string Limits =
        "Not checked: other versions that are still running, other repositories and applications on this database, views and " +
        "procedures created outside of the migrations, columns read with SELECT *, submodules, files behind Git LFS pointers, " +
        "and names outside ASCII in files with a legacy code page.";

    internal string Title => $"Checked against release {Ref} ({Commit})";
}
