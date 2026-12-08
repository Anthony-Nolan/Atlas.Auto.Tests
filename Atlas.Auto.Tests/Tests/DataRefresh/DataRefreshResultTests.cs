using Atlas.Auto.Tests.TestHelpers.Attributes;
using Atlas.Auto.Tests.TestHelpers.SourceData;
using Atlas.Auto.Tests.TestHelpers.TestSteps;

namespace Atlas.Auto.Tests.Tests.DataRefresh;

/// <summary>
/// Checks what the last data refresh left in the active matching database, without running a refresh (it takes hours):
/// after a successful refresh the database it filled becomes the active one.
/// </summary>
[TestFixture]
[Category($"{TestConstants.DataRefreshTestTag}_{nameof(DataRefreshResultTests)}")]
internal class DataRefreshResultTests : TestBase
{
    public DataRefreshResultTests() : base(nameof(DataRefreshResultTests))
    {
    }

    /// <summary>
    /// QA-2963: donors with a NEW allele that the last data refresh loaded keep NEW in the matching database as an HLA
    /// name with no P groups, while every known allele of the donor has P groups.
    /// </summary>
    [Test]
    [ManualTest("QA-2423")]
    [AutoTest("QA-2963")]
    public async Task DataRefresh_NewAlleleDonors_HaveNoPGroupsInMatching()
    {
        var steps = new DonorImportTestSteps(Provider, BuildTestLogger(nameof(DataRefresh_NewAlleleDonors_HaveNoPGroupsInMatching)));

        // Real donors the refresh loaded and donor management has not updated since: one per locus with NEW, each donor once
        var donors = await steps.FindDonorsLoadedByDataRefreshWithNewAllele();
        if (donors.Count == 0)
        {
            Assert.Inconclusive("No donor loaded by the last data refresh has NEW at any matching locus: " +
                "environment data, not an Atlas bug");
        }

        // Matching tables: NEW has no P groups, every known allele has P groups
        foreach (var donor in donors)
        {
            await steps.NewAllelesShouldHaveNoPGroups(donor);
        }
    }
}
