namespace MigrationGuard.Core;

/// <summary>A place in a migration's source file, read from the debug symbols of the migrations assembly.</summary>
/// <param name="FilePath">The path as the compiler recorded it. The CLI replaces it with a path relative to
/// the repository when it finds the file there.</param>
/// <param name="Line">1-based line number.</param>
public sealed record SourceLocation(string FilePath, int Line);
