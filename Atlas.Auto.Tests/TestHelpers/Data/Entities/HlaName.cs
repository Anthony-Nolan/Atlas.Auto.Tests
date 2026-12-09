using System.ComponentModel.DataAnnotations.Schema;

namespace Atlas.Auto.Tests.TestHelpers.Data.Entities;

/// <summary>
/// An HLA name of the matching database, shared by all loci: "*01:01", "NEW" and so on.
/// </summary>
[Table("HlaNames")]
public class HlaName
{
    public int Id { get; set; }

    public string Name { get; set; } = null!;
}
