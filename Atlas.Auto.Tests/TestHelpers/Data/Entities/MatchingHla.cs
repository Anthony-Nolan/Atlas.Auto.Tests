using System.ComponentModel.DataAnnotations.Schema;
using Atlas.Common.Public.Models.GeneticData;

namespace Atlas.Auto.Tests.TestHelpers.Data.Entities;

/// <summary>
/// One position of a donor at one locus in the matching database: a MatchingHlaAt{Locus} row with its HlaNames name
/// and how many HlaNamePGroupRelationAt{Locus} rows that name has. Read by SQL, not a table of its own.
/// </summary>
public class MatchingHla
{
    /// <summary>1 or 2: Atlas TypePosition, stored as an integer. Use <see cref="Position"/> in checks.</summary>
    public int TypePosition { get; init; }

    public string HlaName { get; init; } = null!;

    public int PGroupCount { get; init; }

    /// <summary>
    /// <see cref="TypePosition"/> as <see cref="LocusPosition"/>: Atlas stores position One as 1 and Two as 2,
    /// while LocusPosition.One is 0, so the numbers cannot be compared directly.
    /// </summary>
    [NotMapped]
    public LocusPosition Position => TypePosition switch
    {
        1 => LocusPosition.One,
        2 => LocusPosition.Two,
        _ => throw new ArgumentOutOfRangeException(nameof(TypePosition), TypePosition, "Atlas TypePosition is 1 or 2"),
    };
}
