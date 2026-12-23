namespace MigrationGuard.Core;

/// <summary>What the release that runs on the database says about the column or table of an operation (ADR-007).</summary>
public enum ReleaseVerdict
{
    /// <summary>The comparison was not possible; a note in the report says why.</summary>
    NotCompared,

    /// <summary>The model of the release maps the object, so its running instances use it.</summary>
    StillMapped,

    /// <summary>No model up to the release ever mapped the object, so the models do not tell whether it is used.</summary>
    NeverMapped,

    /// <summary>The model of the release does not map the object, but something in the release may still use it.</summary>
    Unconfirmed,

    /// <summary>The model of the release does not map the object, and nothing else in the release mentions it.</summary>
    NotUsed,
}
