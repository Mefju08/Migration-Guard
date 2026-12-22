namespace MigrationGuard.Core;

/// <summary>
/// The group an edition of SQL Server belongs to. Only the first one has online operations and adds a NOT NULL column
/// with a constant default without a rewrite.
/// https://learn.microsoft.com/sql/sql-server/editions-and-components-of-sql-server-2022
/// </summary>
public enum SqlServerEdition
{
    /// <summary>Enterprise, and the editions with its features: Developer, Enterprise Developer and Evaluation.</summary>
    Enterprise,

    /// <summary>Standard, and the other editions without the features of Enterprise: Standard Developer, Web and Express.</summary>
    Standard,
}
