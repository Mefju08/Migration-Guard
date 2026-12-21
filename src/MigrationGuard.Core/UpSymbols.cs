using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Runtime.CompilerServices;

namespace MigrationGuard.Core;

/// <summary>
/// Source lines of the <c>Up</c> methods in one assembly, from its portable debug symbols — a <c>.pdb</c> next
/// to it or embedded in it. Symbols decide only where a finding points, so whatever is wrong with them
/// (missing, another build's, damaged) means "no locations" and nothing else (ADR-005).
/// </summary>
internal static class UpSymbols
{
    /// <summary>Per assembly: the statements in IL order, by the metadata token of the method.</summary>
    private static readonly ConditionalWeakTable<Assembly, Dictionary<int, List<(int IlOffset, SourceLocation Location)>>> Cache = new();

    /// <summary>The first line of the method body, or null when unknown.</summary>
    public static SourceLocation? FirstLine(MethodInfo up) => StatementsOf(up)?[0].Location;

    /// <summary>The statement that contains the IL offset, or null when unknown.</summary>
    public static SourceLocation? At(MethodInfo up, int ilOffset) =>
        StatementsOf(up)?.LastOrDefault(statement => statement.IlOffset <= ilOffset).Location;

    private static List<(int IlOffset, SourceLocation Location)>? StatementsOf(MethodInfo up) =>
        Cache.GetValue(up.Module.Assembly, assembly => Read(assembly.Location)).GetValueOrDefault(up.MetadataToken);

    private static Dictionary<int, List<(int, SourceLocation)>> Read(string assemblyPath)
    {
        if (assemblyPath.Length == 0) // loaded from memory
            return [];

        try
        {
            using var assembly = new PEReader(File.OpenRead(assemblyPath));
            if (!assembly.TryOpenAssociatedPortablePdb(
                    assemblyPath,
                    path => File.Exists(path) ? File.OpenRead(path) : null,
                    out MetadataReaderProvider? symbols,
                    out _))
                return [];

            using (symbols)
                return Read(assembly.GetMetadataReader(), symbols!.GetMetadataReader());
        }
        catch (Exception)
        {
            // Damaged symbols fail in many ways (BadImageFormat, InvalidData, out-of-range offsets, I/O), and
            // none of them may turn a readable migration into "could not analyze".
            return [];
        }
    }

    private static Dictionary<int, List<(int, SourceLocation)>> Read(MetadataReader assembly, MetadataReader symbols)
    {
        var methods = new Dictionary<int, List<(int, SourceLocation)>>();
        var paths = new Dictionary<DocumentHandle, string>();
        foreach (MethodDefinitionHandle handle in assembly.MethodDefinitions)
        {
            if (!assembly.StringComparer.Equals(assembly.GetMethodDefinition(handle).Name, UpMethod.Name))
                continue;

            List<(int, SourceLocation)> statements = symbols
                .GetMethodDebugInformation(handle.ToDebugInformationHandle())
                .GetSequencePoints()
                .Where(point => !point.IsHidden)
                .Select(point => (point.Offset, new SourceLocation(PathOf(point.Document), point.StartLine)))
                .ToList();
            if (statements.Count > 0)
                methods.Add(MetadataTokens.GetToken(handle), statements);
        }

        return methods;

        string PathOf(DocumentHandle document)
        {
            if (!paths.TryGetValue(document, out string? path))
                paths[document] = path = symbols.GetString(symbols.GetDocument(document).Name);
            return path;
        }
    }
}
