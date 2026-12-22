using Microsoft.EntityFrameworkCore;

namespace MigrationGuard.ReleaseFixtures;

public class Animal
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
}

public class Cat : Animal
{
    public int Lives { get; set; }
    public Address Shelter { get; set; } = new();
    public Metadata Chip { get; set; } = new();
}

public class Vehicle
{
    public int Id { get; set; }
    public int Wheels { get; set; }
}

public class Truck : Vehicle
{
    public int Load { get; set; }
    public Address Garage { get; set; } = new();
}

public abstract class Payment
{
    public Guid Id { get; set; }
    public decimal Total { get; set; }
}

public class CardPayment : Payment
{
    public string Network { get; set; } = "";
    public Address Billing { get; set; } = new();
#if NET10_0_OR_GREATER
    public Metadata Terms { get; set; } = new();
#endif
}

public class CashPayment : Payment
{
    public string? Desk { get; set; }
}

public class Address
{
    public string Street { get; set; } = "";
    public string? City { get; set; }
}

public class Label
{
    public string? Text { get; set; }
}

public class Metadata
{
    public string? Source { get; set; }
    public List<Label> Labels { get; set; } = [];
}

public class Person
{
    public int Id { get; set; }
    public string FullName { get; set; } = "";
    public string Biography { get; set; } = "";
    public List<string> Aliases { get; set; } = [];
    public Address Home { get; set; } = new();
    public Address Work { get; set; } = new();
    public Metadata Metadata { get; set; } = new();
    public Metadata? Extra { get; set; }
    public List<Label> Tags { get; set; } = [];
    public List<Hobby> Hobbies { get; set; } = [];
}

public class Hobby
{
    public int Id { get; set; }
    public HobbyDetails? Details { get; set; }
    public List<Person> People { get; set; } = [];
}

/// <summary>Shares the table with <see cref="Hobby"/>.</summary>
public class HobbyDetails
{
    public int Id { get; set; }
    public string Equipment { get; set; } = "";
}

public class PersonSummary
{
    public int Id { get; set; }
    public string? Line { get; set; }
}

public class Import
{
    public int Id { get; set; }
}

#if NET10_0_OR_GREATER
public class SpecialParcel : Parcel
{
    public Metadata Handling { get; set; } = new();
}

/// <summary>Complex types in JSON columns and optional ones, which EF Core has since version 10.</summary>
public class Parcel
{
    public int Id { get; set; }
    public Metadata Contents { get; set; } = new();
    public Metadata? Customs { get; set; }
    public List<Address> Stops { get; set; } = [];
    public Address? ReturnTo { get; set; }
}
#endif

/// <summary>One entity per way of mapping a property to a column.</summary>
public class ShapesContext : DbContext
{
    protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder) => optionsBuilder.UseNpgsql("Host=localhost");

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema("app");

        modelBuilder.Entity<Animal>();
        modelBuilder.Entity<Cat>(cat =>
        {
            cat.Property(c => c.Lives).HasColumnName("cat_lives");
            cat.ComplexProperty(c => c.Shelter);
            cat.OwnsOne(c => c.Chip, chip =>
            {
                chip.ToJson("chip_json");
                chip.OwnsMany(m => m.Labels);
            });
            cat.Navigation(c => c.Chip).IsRequired();
        });

        modelBuilder.Entity<Vehicle>().UseTptMappingStrategy();
        modelBuilder.Entity<Truck>(truck =>
        {
            truck.ToTable("Trucks");
            truck.ComplexProperty(t => t.Garage);
        });

        modelBuilder.Entity<Payment>().UseTpcMappingStrategy();
        modelBuilder.Entity<CardPayment>(card =>
        {
            card.ToTable("CardPayments");
            card.ComplexProperty(c => c.Billing);
        });
        modelBuilder.Entity<CashPayment>().ToTable("CashPayments");

        modelBuilder.Entity<Person>(person =>
        {
            person.ToTable("People");
            person.SplitToTable("Biographies", table => table.Property(p => p.Biography));
            person.Property(p => p.FullName).HasColumnName("full_name");
            person.Property<string>("Shadow").HasColumnName("shadow_col");
            person.OwnsOne(p => p.Home);
            person.ComplexProperty(p => p.Work);
            person.OwnsOne(p => p.Metadata, metadata =>
            {
                metadata.ToJson("metadata_json");
                metadata.OwnsMany(m => m.Labels);
            });
            person.Navigation(p => p.Metadata).IsRequired();
            person.OwnsOne(p => p.Extra, extra =>
            {
                extra.ToJson();
                extra.OwnsMany(m => m.Labels);
            });
            person.OwnsMany(p => p.Tags, tags => tags.ToJson("tags_json"));
        });
        modelBuilder.Entity<Hobby>().ToTable("Hobbies", "other")
            .HasOne(hobby => hobby.Details).WithOne().HasForeignKey<HobbyDetails>(details => details.Id);
        modelBuilder.Entity<HobbyDetails>().ToTable("Hobbies", "other");

        modelBuilder.Entity<PersonSummary>().ToView("person_summaries");
        modelBuilder.Entity<Import>().ToTable("Imports", table => table.ExcludeFromMigrations());

#if NET10_0_OR_GREATER
        modelBuilder.Entity<Parcel>(parcel =>
        {
            parcel.ToTable("Parcels");
            parcel.ComplexProperty(p => p.Contents, contents =>
            {
                contents.ToJson("contents_json");
                contents.ComplexCollection(m => m.Labels);
            });
            parcel.ComplexProperty(p => p.Customs, customs =>
            {
                customs.ToJson();
                customs.ComplexCollection(m => m.Labels);
            });
            parcel.ComplexCollection(p => p.Stops, stops => stops.ToJson("stops_json"));
            parcel.ComplexProperty(p => p.ReturnTo);
        });
        modelBuilder.Entity<SpecialParcel>().ComplexProperty(p => p.Handling, handling =>
        {
            handling.ToJson("handling_json");
            handling.ComplexCollection(m => m.Labels);
        });
        modelBuilder.Entity<CardPayment>().ComplexProperty(c => c.Terms, terms =>
        {
            terms.ToJson("terms_json");
            terms.ComplexCollection(m => m.Labels);
        });
#endif
    }
}
