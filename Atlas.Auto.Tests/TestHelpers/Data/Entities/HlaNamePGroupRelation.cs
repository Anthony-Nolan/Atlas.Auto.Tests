namespace Atlas.Auto.Tests.TestHelpers.Data.Entities;

/// <summary>
/// A row of HlaNamePGroupRelationAt{Locus}: one P group of an HLA name at one locus. An HLA name that cannot be
/// matched, such as NEW, has no rows. The five per-locus tables have the same columns, so this one class is mapped to
/// each of them (see <see cref="AtlasMatchingContext.HlaNamePGroupRelationsAt"/>).
/// </summary>
public class HlaNamePGroupRelation
{
    public long Id { get; set; }

    public int HlaNameId { get; set; }

    public int PGroupId { get; set; }
}
