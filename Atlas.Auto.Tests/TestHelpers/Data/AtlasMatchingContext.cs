using Atlas.Auto.Tests.TestHelpers.Data.Entities;
using Atlas.Common.Public.Models.GeneticData;
using Microsoft.EntityFrameworkCore;

namespace Atlas.Auto.Tests.TestHelpers.Data;

internal class AtlasMatchingContext(DbContextOptions<AtlasMatchingContext> options) : DbContext(options)
{
    /// <summary>
    /// Loci that have HLA tables in the matching database, with the suffix of their table names: all but DPB1,
    /// which is not used in matching.
    /// </summary>
    public static readonly IReadOnlyDictionary<Locus, string> MatchingLociTableSuffixes = new Dictionary<Locus, string>
    {
        [Locus.A] = "A",
        [Locus.B] = "B",
        [Locus.C] = "C",
        [Locus.Dqb1] = "DQB1",
        [Locus.Drb1] = "DRB1",
    };

    public DbSet<MatchingAlgorithmDonor> Donors { get; set; } = null!;
    public DbSet<DonorManagementLog> DonorManagementLogs { get; set; } = null!;
    public DbSet<DonorSubjectGenotypeSet> DonorSubjectGenotypeSets { get; set; } = null!;
    public DbSet<SubjectGenotypeSetValue> SubjectGenotypeSetValues { get; set; } = null!;
    public DbSet<HlaName> HlaNames { get; set; } = null!;

    /// <summary>MatchingHlaAt{Locus}: donor positions at the locus and their HLA names.</summary>
    public IQueryable<MatchingHlaRow> MatchingHlaAt(Locus locus) =>
        Set<MatchingHlaRow>(MatchingHlaTableName(TableSuffix(locus)));

    /// <summary>HlaNamePGroupRelationAt{Locus}: P groups of each HLA name at the locus.</summary>
    public IQueryable<HlaNamePGroupRelation> HlaNamePGroupRelationsAt(Locus locus) =>
        Set<HlaNamePGroupRelation>(PGroupRelationTableName(TableSuffix(locus)));

    protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
    {
        optionsBuilder.UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking);
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        // Atlas stores the key as its member name, not its int value
        modelBuilder.Entity<DonorSubjectGenotypeSet>().Property(x => x.AllowedLociKey).HasConversion<string>();
        modelBuilder.Entity<SubjectGenotypeSetValue>().Property(x => x.AllowedLociKey).HasConversion<string>();

        // The per-locus tables have the same columns: one class each, mapped to the table of every locus by name
        foreach (var suffix in MatchingLociTableSuffixes.Values)
        {
            modelBuilder.SharedTypeEntity<MatchingHlaRow>(MatchingHlaTableName(suffix))
                .ToTable(MatchingHlaTableName(suffix));
            modelBuilder.SharedTypeEntity<HlaNamePGroupRelation>(PGroupRelationTableName(suffix))
                .ToTable(PGroupRelationTableName(suffix));
        }
    }

    private static string MatchingHlaTableName(string suffix) => $"MatchingHlaAt{suffix}";

    private static string PGroupRelationTableName(string suffix) => $"HlaNamePGroupRelationAt{suffix}";

    private static string TableSuffix(Locus locus) =>
        MatchingLociTableSuffixes.TryGetValue(locus, out var suffix)
            ? suffix
            : throw new ArgumentOutOfRangeException(nameof(locus), locus, "The matching database has no HLA tables for this locus");
}
