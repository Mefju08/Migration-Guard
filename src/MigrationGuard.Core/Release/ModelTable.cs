namespace MigrationGuard.Core.Release;

/// <summary>A table the model of a migration maps, as plain data without types of EF Core.</summary>
/// <param name="Entities">Short names of the entity types mapped to it, without types owned by one of them.</param>
internal sealed record ModelTable(
    string? Schema, string Name, IReadOnlyList<string> Entities, IReadOnlyList<ModelColumn> Columns);

/// <param name="Properties">Names of the properties, or of the navigations in case of a JSON column.</param>
/// <param name="IsRequired">The column does not take <c>NULL</c>.</param>
/// <param name="Type">The store type, when the model names it. <c>migrations add</c> always writes it.</param>
internal sealed record ModelColumn(string Name, IReadOnlyList<string> Properties, bool IsRequired, string? Type = null);
