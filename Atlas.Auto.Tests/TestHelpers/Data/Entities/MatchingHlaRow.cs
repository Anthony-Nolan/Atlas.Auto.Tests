namespace Atlas.Auto.Tests.TestHelpers.Data.Entities;

/// <summary>
/// A row of MatchingHlaAt{Locus}: one position of a donor at one locus, pointing to its HLA name.
/// The five per-locus tables have the same columns, so this one class is mapped to each of them
/// (see <see cref="AtlasMatchingContext.MatchingHlaAt"/>).
/// </summary>
public class MatchingHlaRow
{
    public long Id { get; set; }

    public int DonorId { get; set; }

    /// <summary>1 or 2: Atlas TypePosition, stored as an integer.</summary>
    public int TypePosition { get; set; }

    public int HlaNameId { get; set; }
}
