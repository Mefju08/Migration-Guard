using System.Diagnostics;
using System.Reflection;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace MigrationGuard.Core;

/// <summary>
/// Runs a migration's <c>Up</c> the way <c>Migration.UpOperations</c> does, and remembers which statement
/// added each operation (ADR-005).
/// </summary>
internal static class UpMethod
{
    public const string Name = "Up";

    private const BindingFlags AnyInstance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

    private static readonly MethodInfo Definition = typeof(Migration).GetMethod(Name, AnyInstance)!;

    /// <summary>The first line of the <c>Up</c> this migration type runs, or null when unknown.</summary>
    public static SourceLocation? FirstLine(Type migrationType) =>
        UpSymbols.FirstLine(migrationType.GetMethods(AnyInstance).First(IsUp));

    public static (IReadOnlyList<MigrationOperation> Operations, IReadOnlyDictionary<MigrationOperation, SourceLocation> Locations)
        Run(Migration migration)
    {
        // EF Core executes what the property returns, so a migration that replaces it is read through it.
        if (migration.GetType().GetMethod($"get_{nameof(Migration.UpOperations)}")?.DeclaringType != typeof(Migration))
            return (migration.UpOperations, new Dictionary<MigrationOperation, SourceLocation>());

        var builder = new LocatingMigrationBuilder(migration.ActiveProvider);
        // A delegate rather than MethodInfo.Invoke: an exception from Up keeps its own type.
        Definition.CreateDelegate<Action<MigrationBuilder>>(migration)(builder);
        return builder.Collected();
    }

    private static bool IsUp(MethodBase? method) =>
        method is MethodInfo { Name: Name } candidate && candidate.GetBaseDefinition() == Definition;

    /// <summary>
    /// Every builder method adds its operation through the virtual <see cref="Operations"/> property, so the
    /// call stack at that moment contains the statement in <c>Up</c>. The operation is only added after the
    /// property returns, hence the pending statement.
    /// </summary>
    private sealed class LocatingMigrationBuilder(string? activeProvider) : MigrationBuilder(activeProvider)
    {
        private readonly Dictionary<MigrationOperation, SourceLocation> _locations = new(ReferenceEqualityComparer.Instance);
        private SourceLocation? _pending;
        private int _located;

        public override List<MigrationOperation> Operations
        {
            get
            {
                LocateAdded();
                _pending = CallingStatement();
                return base.Operations;
            }
        }

        public (IReadOnlyList<MigrationOperation>, IReadOnlyDictionary<MigrationOperation, SourceLocation>) Collected()
        {
            LocateAdded();
            return (base.Operations, _locations);
        }

        private void LocateAdded()
        {
            List<MigrationOperation> operations = base.Operations;
            // Up can also remove operations, so the list may be shorter than last time.
            for (_located = Math.Min(_located, operations.Count); _located < operations.Count; _located++)
            {
                if (_pending is not null)
                    _locations.TryAdd(operations[_located], _pending);
            }
        }

        /// <summary>Null when the runtime optimized the frame away or the symbols are not usable; the finding
        /// then points at the first line of <c>Up</c>, or nowhere.</summary>
        private static SourceLocation? CallingStatement()
        {
            StackFrame? frame = new StackTrace(fNeedFileInfo: false).GetFrames().FirstOrDefault(f => IsUp(f.GetMethod()));
            return frame is null ? null : UpSymbols.At((MethodInfo)frame.GetMethod()!, frame.GetILOffset());
        }
    }
}
