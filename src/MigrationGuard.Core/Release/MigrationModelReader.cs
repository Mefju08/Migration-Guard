using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;

namespace MigrationGuard.Core.Release;

/// <summary>
/// Reads which tables and columns the model of a migration (<see cref="Migration.TargetModel"/>) or the current one
/// (<see cref="ModelSnapshot.Model"/>) maps. The model is built by the EF Core the migration was scaffolded with, so the
/// CLI runs this class in a second copy of the assembly next to that EF Core and passes the result on as JSON.
/// </summary>
internal static class MigrationModelReader
{
    /// <summary>The column of a type stored as JSON; set on the outermost owned entity type or complex type.</summary>
    private const string JsonColumn = RelationalAnnotationNames.ContainerColumnName;

    public static string ReadAsJson(Type modelSource) => JsonSerializer.Serialize(Read(modelSource));

    /// <param name="modelSource">Type of a migration or of a snapshot.</param>
    /// <exception cref="InvalidOperationException">The model maps something in a way this class does not know, so it
    /// cannot say what the release uses.</exception>
    public static IReadOnlyList<ModelTable> Read(Type modelSource)
    {
        object source = Activator.CreateInstance(modelSource)!;
        IReadOnlyModel model = source is ModelSnapshot snapshot ? snapshot.Model : ((Migration)source).TargetModel;
        var tables = new Dictionary<StoreObjectIdentifier, Table>();
        foreach (IReadOnlyEntityType entity in model.GetEntityTypes())
        {
            // None when the entity is mapped to a view, a query or a function only.
            StoreObjectIdentifier[] stores =
            [
                .. entity.GetMappingFragments(StoreObjectType.Table).Select(fragment => fragment.StoreObject),
            ];
            if (StoreObjectIdentifier.Create(entity, StoreObjectType.Table) is { } main)
                stores = [main, .. stores];

            foreach (StoreObjectIdentifier store in stores)
            {
                if (!tables.TryGetValue(store, out Table? table))
                    tables.Add(store, table = new Table());
                // An owned type in the table of its owner is reached through the owner, and other tables can use it too.
                if (entity.FindOwnership() is not { } ownership
                    || StoreObjectIdentifier.Create(ownership.PrincipalEntityType, StoreObjectType.Table) != store)
                    table.Entities.Add(ShortName(entity));
                AddColumns(table, entity, store);
            }

            if (stores.Length > 0 && !entity.IsMappedToJson())
                RequireColumns(entity, stores);
        }

        return
        [
            .. from table in tables
               orderby table.Key.Schema, table.Key.Name
               select new ModelTable(
                   table.Key.Schema,
                   table.Key.Name,
                   [.. table.Value.Entities.Order(StringComparer.Ordinal)],
                   [.. table.Value.Columns.Select(column => new ModelColumn(column.Key, [.. column.Value.Properties], column.Value.IsRequired, column.Value.Type) { Facets = column.Value.Facets })]),
        ];
    }

    private static void AddColumns(Table table, IReadOnlyEntityType entity, StoreObjectIdentifier store)
    {
        if (!entity.IsMappedToJson())
        {
            AddColumns(table, entity, store, isOptional: false);
            return;
        }

        // What is inside a document has no columns of its own.
        IReadOnlyForeignKey ownership = entity.FindOwnership()!;
        if (!ownership.PrincipalEntityType.IsMappedToJson())
        {
            // A subtype can own a document only when it shares the table with its base type.
            bool isRequired = ownership is { IsRequiredDependent: true, IsUnique: true, PrincipalEntityType.BaseType: null };
            table.Add((string)entity[JsonColumn]!, ownership.PrincipalToDependent!.Name, isRequired);
        }
    }

    private static void AddColumns(Table table, IReadOnlyTypeBase type, StoreObjectIdentifier store, bool isOptional)
    {
        foreach (IReadOnlyProperty property in type.GetProperties())
        {
            if (property.GetColumnName(store) is { } column)
                table.Add(column, property.Name, !isOptional && !property.IsColumnNullable(store), property.GetColumnType(store), FacetsOf(property, store));
        }

        foreach (IReadOnlyComplexProperty property in type.GetComplexProperties())
        {
            bool isOptionalHere = isOptional || property.IsNullable || SharesTableWithBaseType(property.DeclaringType, store);
            if (property.ComplexType[JsonColumn] is string column)
                table.Add(column, property.Name, !isOptionalHere);
            else
                AddColumns(table, property.ComplexType, store, isOptionalHere);
        }
    }

    private static ColumnFacets FacetsOf(IReadOnlyProperty property, StoreObjectIdentifier store) => new(
        property.GetMaxLength(store),
        property.GetPrecision(store),
        property.GetScale(store),
        property.IsUnicode(store),
        property.IsFixedLength(store),
        property is { IsConcurrencyToken: true, ValueGenerated: ValueGenerated.OnAddOrUpdate });

    /// <summary>The rows of the base type and of its other subtypes then leave the column empty.</summary>
    private static bool SharesTableWithBaseType(IReadOnlyTypeBase type, StoreObjectIdentifier store) =>
        type is IReadOnlyEntityType { BaseType: { } baseType }
        && StoreObjectIdentifier.Create(baseType, StoreObjectType.Table) == store;

    /// <summary>A property without a column means that a later EF Core has a mapping this class does not know.</summary>
    private static void RequireColumns(IReadOnlyTypeBase type, StoreObjectIdentifier[] stores)
    {
        IReadOnlyProperty? unknown = type.GetDeclaredProperties()
            .FirstOrDefault(property => stores.All(store => property.GetColumnName(store) is null));
        if (unknown is not null)
            throw new InvalidOperationException($"the model has no column for the property {ShortName(type)}.{unknown.Name}");

        foreach (IReadOnlyComplexProperty property in type.GetDeclaredComplexProperties())
        {
            if (property.ComplexType[JsonColumn] is null)
                RequireColumns(property.ComplexType, stores);
        }
    }

    /// <summary>
    /// The model of a migration has names instead of CLR types: "Shop.Order", "Shop.Outer+Order", "Shop.Page&lt;Shop.Order>",
    /// and "Shop.Order.Address#Address" for an owned or a complex type.
    /// </summary>
    private static string ShortName(IReadOnlyTypeBase type)
    {
        string name = type.Name[(type.Name.LastIndexOf('#') + 1)..].Split('<')[0];
        return name[(name.LastIndexOfAny(['.', '+']) + 1)..];
    }

    private sealed class Table
    {
        public HashSet<string> Entities { get; } = new(StringComparer.Ordinal);

        public Dictionary<string, (HashSet<string> Properties, bool IsRequired, string? Type, ColumnFacets Facets)> Columns { get; } = new(StringComparer.Ordinal);

        /// <summary>Several types can share a column; it is required as soon as one of them requires it.</summary>
        public void Add(string column, string property, bool isRequired, string? type = null, ColumnFacets? facets = null)
        {
            if (!Columns.TryGetValue(column, out var known))
                known = (new HashSet<string>(StringComparer.Ordinal), false, type, facets ?? new ColumnFacets());
            else if (known.Type is null)
                (known.Type, known.Facets) = (type, facets ?? known.Facets);
            known.Properties.Add(property);
            Columns[column] = (known.Properties, known.IsRequired || isRequired, known.Type, known.Facets);
        }
    }
}
