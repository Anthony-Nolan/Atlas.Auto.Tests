using Atlas.Auto.Tests.TestHelpers.Data;
using Atlas.Auto.Tests.TestHelpers.Data.Entities;
using Atlas.Auto.Tests.TestHelpers.SourceData;
using Atlas.Common.Public.Models.GeneticData;
using Microsoft.EntityFrameworkCore;

namespace Atlas.Auto.Tests.TestHelpers.Services;

/// <summary>
/// Reads donor HLA from the per-locus tables of the active matching database: MatchingHlaAt{Locus} (donor position →
/// HLA name), HlaNames, HlaNamePGroupRelationAt{Locus} (HLA name → P groups). Atlas has these tables for A, B, C,
/// DQB1 and DRB1 only: DPB1 is not used in matching.
/// </summary>
internal class MatchingHlaReader(IDbContextFactory<AtlasMatchingContext> matchingFactory)
{
    /// <summary>
    /// Data refresh writes this as DonorManagementLogs.SequenceNumberOfLastUpdate; donor management writes the Service
    /// Bus sequence number, so this value means donor management has not updated the donor since the refresh.
    /// </summary>
    /// <remarks>
    /// Set in Atlas DonorImporter (data refresh), next to "TODO: ATLAS-972: Confirm this is unused and remove".
    /// If Atlas removes it, <see cref="FindDonorLoadedByDataRefreshWithNewAllele"/> finds no donor while the database
    /// still has NEW, and the test fails pointing to ATLAS-972.
    /// </remarks>
    private const long SequenceNumberWrittenByDataRefresh = -1;

    /// <summary>Loci that have HLA tables in the matching database: all but DPB1.</summary>
    public static IEnumerable<Locus> MatchingLoci => AtlasMatchingContext.MatchingLociTableSuffixes.Keys;

    /// <returns>The donor's positions at the locus; empty until donor management has written the donor.</returns>
    public async Task<IReadOnlyCollection<MatchingHla>> GetMatchingHla(int atlasDonorId, Locus locus)
    {
        await using var ctx = matchingFactory.CreateDbContext();
        var pGroupRelations = ctx.HlaNamePGroupRelationsAt(locus);

        // Each position with its HLA name and how many P groups that name has at this locus
        return await ctx.MatchingHlaAt(locus)
            .Where(m => m.DonorId == atlasDonorId)
            .Join(ctx.HlaNames, m => m.HlaNameId, n => n.Id,
                (m, n) => new MatchingHla
                {
                    TypePosition = m.TypePosition,
                    HlaName = n.Name,
                    PGroupCount = pGroupRelations.Count(r => r.HlaNameId == m.HlaNameId),
                })
            .ToListAsync();
    }

    /// <returns>Id of NEW in HlaNames, one name for all loci; null if no donor of the database has NEW.</returns>
    public async Task<int?> GetNewAlleleNameId()
    {
        await using var ctx = matchingFactory.CreateDbContext();
        return await ctx.HlaNames
            .Where(n => n.Name == HlaTypings.NewAllele)
            .Select(n => (int?)n.Id)
            .SingleOrDefaultAsync();
    }

    /// <returns>How many P groups the HLA name has at the locus: HlaNamePGroupRelationAt{Locus} rows of the name.</returns>
    public async Task<int> CountPGroups(int hlaNameId, Locus locus)
    {
        await using var ctx = matchingFactory.CreateDbContext();
        return await ctx.HlaNamePGroupRelationsAt(locus).CountAsync(r => r.HlaNameId == hlaNameId);
    }

    /// <summary>
    /// A donor the last data refresh loaded into the active matching database, with NEW at the locus: NEW at both
    /// positions if there is one (see <see cref="SequenceNumberWrittenByDataRefresh"/>).
    /// </summary>
    /// <returns>Null if the environment has no such donor.</returns>
    public async Task<MatchingAlgorithmDonor?> FindDonorLoadedByDataRefreshWithNewAllele(Locus locus)
    {
        await using var ctx = matchingFactory.CreateDbContext();
        var newAlleleNameIds = ctx.HlaNames
            .Where(n => n.Name == HlaTypings.NewAllele)
            .Select(n => n.Id);

        // Starts from the MatchingHlaAt rows with NEW (index on HlaNameId), so it does not scan Donors (tens of millions of rows)
        var donorsWithNew = ctx.MatchingHlaAt(locus)
            .Where(m => newAlleleNameIds.Contains(m.HlaNameId))
            .GroupBy(m => m.DonorId)
            .Select(g => new { DonorId = g.Key, NewPositionCount = g.Count() });

        var notUpdatedSinceRefresh = ctx.DonorManagementLogs
            .Where(l => l.SequenceNumberOfLastUpdate == SequenceNumberWrittenByDataRefresh);
        var searchableDonors = ctx.Donors
            .Where(d => d.IsAvailableForSearch);

        return await donorsWithNew
            .Join(notUpdatedSinceRefresh, w => w.DonorId, l => l.DonorId, (w, _) => w)
            .Join(searchableDonors, w => w.DonorId, d => d.DonorId, (w, d) => new { w.NewPositionCount, Donor = d })
            // NEW at both positions first, then the lowest DonorId, so reruns pick the same donor
            .OrderByDescending(x => x.NewPositionCount)
            .ThenBy(x => x.Donor.DonorId)
            .Select(x => x.Donor)
            .FirstOrDefaultAsync();
    }
}
