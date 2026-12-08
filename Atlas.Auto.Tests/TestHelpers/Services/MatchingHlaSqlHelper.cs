using Atlas.Auto.Tests.TestHelpers.Data;
using Atlas.Auto.Tests.TestHelpers.Data.Entities;
using Atlas.Auto.Tests.TestHelpers.SourceData;
using Atlas.Common.Public.Models.GeneticData;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace Atlas.Auto.Tests.TestHelpers.Services;

/// <summary>
/// Reads donor HLA from the per-locus tables of the active matching database: MatchingHlaAt{Locus} (donor position →
/// HLA name), HlaNames, HlaNamePGroupRelationAt{Locus} (HLA name → P groups). Atlas has these tables for A, B, C,
/// DQB1 and DRB1 only: DPB1 is not used in matching.
/// </summary>
internal class MatchingHlaSqlHelper(IDbContextFactory<AtlasMatchingContext> matchingFactory)
{
    private static readonly IReadOnlyDictionary<Locus, string> TableSuffixes = new Dictionary<Locus, string>
    {
        [Locus.A] = "A",
        [Locus.B] = "B",
        [Locus.C] = "C",
        [Locus.Dqb1] = "DQB1",
        [Locus.Drb1] = "DRB1",
    };

    /// <summary>Loci that have HLA tables in the matching database: all but DPB1.</summary>
    public static IEnumerable<Locus> MatchingLoci => TableSuffixes.Keys;

    /// <returns>The donor's positions at the locus; empty until donor management has written the donor.</returns>
    public async Task<IReadOnlyCollection<MatchingHla>> GetMatchingHla(int atlasDonorId, Locus locus)
    {
        if (!TableSuffixes.TryGetValue(locus, out var suffix))
        {
            throw new ArgumentOutOfRangeException(nameof(locus), locus, "The matching database has no HLA tables for this locus");
        }

        // Table names come from the fixed list above, so only the donor id is a parameter
        var sql = $"""
            SELECT m.TypePosition, n.Name AS HlaName,
                (SELECT COUNT(*) FROM HlaNamePGroupRelationAt{suffix} r WHERE r.HlaNameId = m.HlaNameId) AS PGroupCount
            FROM MatchingHlaAt{suffix} m
            JOIN HlaNames n ON n.Id = m.HlaNameId
            WHERE m.DonorId = @donorId
            """;

        await using var ctx = matchingFactory.CreateDbContext();
        return await ctx.Database
            .SqlQueryRaw<MatchingHla>(sql, new SqlParameter("@donorId", atlasDonorId))
            .ToListAsync();
    }

    /// <summary>
    /// A donor the last data refresh loaded into the active matching database, with NEW at the locus: NEW at both
    /// positions if there is one. Data refresh writes DonorManagementLogs.SequenceNumberOfLastUpdate = -1; donor
    /// management writes the Service Bus sequence number, so -1 means donor management has not updated it since.
    /// </summary>
    /// <remarks>
    /// The -1 comes from Atlas DonorImporter (data refresh), next to "TODO: ATLAS-972: Confirm this is unused and remove".
    /// If Atlas removes it, this finds no donor and the test becomes Inconclusive: look here first.
    /// </remarks>
    /// <returns>Null if the environment has no such donor.</returns>
    public async Task<MatchingAlgorithmDonor?> FindDonorLoadedByDataRefreshWithNewAllele(Locus locus)
    {
        var suffix = TableSuffixes[locus];

        // Starts from the MatchingHlaAt index on HlaNameId, so it does not scan the Donors table (44 million rows on DEV).
        // ORDER BY: a donor with NEW at both positions first (NewPositionCount 2), then the lowest DonorId, so reruns pick the same donor
        var sql = $"""
            SELECT TOP 1 d.*
            FROM (
                SELECT m.DonorId, COUNT(*) AS NewPositionCount
                FROM MatchingHlaAt{suffix} m
                WHERE m.HlaNameId IN (SELECT n.Id FROM HlaNames n WHERE n.Name = @newAllele)
                GROUP BY m.DonorId
            ) withNew
            JOIN DonorManagementLogs l ON l.DonorId = withNew.DonorId
            JOIN Donors d ON d.DonorId = withNew.DonorId
            WHERE l.SequenceNumberOfLastUpdate = -1 AND d.IsAvailableForSearch = 1
            ORDER BY withNew.NewPositionCount DESC, d.DonorId
            """;

        await using var ctx = matchingFactory.CreateDbContext();
        var donors = await ctx.Donors
            .FromSqlRaw(sql, new SqlParameter("@newAllele", HlaTypings.NewAllele))
            .ToListAsync();
        return donors.FirstOrDefault();
    }
}
