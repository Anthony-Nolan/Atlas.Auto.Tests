namespace Atlas.Auto.Tests.TestHelpers.Data.Entities;

/// <summary>
/// One position of a donor at one locus in the matching database: a MatchingHlaAt{Locus} row with its HlaNames name
/// and how many HlaNamePGroupRelationAt{Locus} rows that name has. Read by SQL, not a table of its own.
/// </summary>
public class MatchingHla
{
    /// <summary>1 or 2: Atlas TypePosition, stored as an integer.</summary>
    public int TypePosition { get; init; }

    public string HlaName { get; init; } = null!;

    public int PGroupCount { get; init; }
}
