using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Metadata.Conventions.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using MigrationGuard.Core;

namespace MigrationGuard.Testing.Tests;

/// <summary>
/// Compares <see cref="ProviderProfile.DefaultColumnType"/> with the SQL that a provider really generates (MC0005).
/// MigrationGuard.Testing.Ef11.Tests compiles this file too, for the providers of EF Core 11.
/// </summary>
internal static class DefaultColumnTypeCheck
{
    private static readonly Action<ColumnOperation>[] Shapes =
    [
        _ => { },
        column => column.MaxLength = 50,
        column => column.MaxLength = 4000,
        column => column.MaxLength = 8000,
        column => { column.MaxLength = 8000; column.IsUnicode = false; },
        column => column.MaxLength = -1,
        column => column.MaxLength = 20_000,
        column => column.IsUnicode = false,
        column => { column.MaxLength = 16; column.IsFixedLength = true; },
        column => column.Precision = 10,
        column => { column.Precision = 10; column.Scale = 3; },
        column => column.IsRowVersion = true,
    ];

    private static readonly Type[] ClrTypes =
    [
        typeof(bool), typeof(byte), typeof(short), typeof(int), typeof(long), typeof(float), typeof(double), typeof(decimal),
        typeof(Guid), typeof(string), typeof(byte[]), typeof(DateTime), typeof(DateTimeOffset), typeof(DateOnly),
        typeof(TimeOnly), typeof(TimeSpan),
    ];

    /// <summary>Writes the same change without the type and with the type of the profile: the SQL has to be equal.</summary>
    /// <returns>The CLR types the profile knows, so that a test cannot pass by comparing nothing.</returns>
    public static IReadOnlyCollection<Type> AssertSameSql(DbContext context, ProviderProfile profile)
    {
        var generator = context.GetService<IMigrationsSqlGenerator>();
        var known = new HashSet<Type>();
        foreach (Type type in ClrTypes)
        {
            IModel indexed = ModelWithIndex(type);
            foreach (Action<ColumnOperation> shape in Shapes)
            {
                AlterColumnOperation unnamed = Create();
                if (profile.DefaultColumnType(unnamed) is not { } columnType)
                    continue;

                AlterColumnOperation named = Create();
                named.ColumnType = columnType;
                known.Add(type);
                Assert.Equal(Sql(named, null), Sql(unnamed, null));
                // A provider may choose another type for a key or an index, and only the model knows about them.
                Assert.Equal(Sql(named, indexed), Sql(unnamed, indexed));

                AlterColumnOperation Create()
                {
                    var operation = new AlterColumnOperation { Table = "Users", Name = "Value", ClrType = type };
                    shape(operation);
                    return operation;
                }
            }
        }

        return known;

        // The generator for SQL Server numbers its variables, and goes on counting between two calls.
        string Sql(MigrationOperation operation, IModel? model) => Regex.Replace(
            string.Concat(generator.Generate([operation], model).Select(command => command.CommandText)), @"@var\d*", "@var");

        IModel ModelWithIndex(Type type)
        {
            var builder = new ModelBuilder(context.GetService<IConventionSetBuilder>().CreateConventionSet());
            builder.Entity("User", entity =>
            {
                entity.ToTable("Users");
                entity.Property<int>("Id");
                entity.Property(type, "Value");
                entity.HasIndex("Value");
            });
            return context.GetService<IModelRuntimeInitializer>().Initialize(builder.FinalizeModel());
        }
    }
}
