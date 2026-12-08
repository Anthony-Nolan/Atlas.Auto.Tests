using Atlas.Auto.Tests.TestHelpers.SourceData;
using Atlas.Common.Public.Models.GeneticData;
using Atlas.Common.Public.Models.GeneticData.PhenotypeInfo.TransferModels;
using Atlas.DonorImport.FileSchema.Models;
using LochNessBuilder;

namespace Atlas.Auto.Tests.TestHelpers.Builders
{
    internal static class ImportedHlaBuilder
    {
        public static Builder<ImportedHla> ValidDnaPhenotype => BuildFromPhenotype(HlaTypings.ValidDnaPhenotype);

        public static Builder<ImportedHla> InvalidHlaAtAllLoci => BuildWithSameHlaAtAllLoci(HlaTypings.InvalidDnaForAnyLocus);

        public static Builder<ImportedHla> SearchTestPhenotype => BuildFromPhenotype(HlaTypings.SearchTestPhenotype);

        public static Builder<ImportedHla> SearchNewPhenotype => BuildFromPhenotype(HlaTypings.SearchNewPhenotype);

        /// <summary>
        /// QA-2423 Test Data with a NEW allele at the given positions of one locus: see <see cref="HlaTypings.WithNewAllele"/>.
        /// </summary>
        public static Builder<ImportedHla> NewAllelePhenotype(Locus locus, IEnumerable<LocusPosition> newPositions) =>
            BuildFromPhenotype(HlaTypings.WithNewAllele(locus, newPositions));

        public static Builder<ImportedHla> PrecomputeTestPhenotype => BuildFromPhenotype(HlaTypings.PrecomputeTestPhenotype);

        public static Builder<ImportedHla> AssociatedAntigenPhenotype => BuildFromPhenotype(HlaTypings.SearchAssociatedPhenotype);

        public static Builder<ImportedHla> ExpandedHlaPhenotype => BuildFromPhenotype(HlaTypings.ExpandedHlaPhenotype);

        public static Builder<ImportedHla> ExpandedHlaPhenotypeWithAlternativeA2 => BuildFromPhenotype(HlaTypings.ExpandedHlaPhenotypeWithAlternativeA2);

        /// <summary>
        /// <see cref="ExpandedHlaPhenotype"/> with an empty first field at required locus A (QA-1928 Test Data 3).
        /// </summary>
        public static Builder<ImportedHla> ExpandedHlaPhenotypeWithEmptyA1 => ExpandedHlaPhenotype
            .WithFactory(h => h.A, () => new ImportedLocus
            {
                Dna = new TwoFieldStringData { Field1 = string.Empty, Field2 = HlaTypings.ExpandedHlaPhenotype.A.Position2 }
            });

        public static Builder<ImportedHla> WithAlternativeHlaAtLocusA(this Builder<ImportedHla> builder)
            => builder.WithFactory(h => h.A, () => ImportedLocusBuilder.BuildLocusWithDna(HlaTypings.AlternativeValidDnaForLocusA));

        public static Builder<ImportedHla> WithNoHlaAtDrb1(this Builder<ImportedHla> builder) => builder.WithNew(h => h.DRB1);

        private static Builder<ImportedHla> BuildFromPhenotype(PhenotypeInfoTransfer<string> phenotype) =>
            Builder<ImportedHla>.New
                .WithFactory(h => h.A, () => ImportedLocusBuilder.BuildLocusWithDna(phenotype.A))
                .WithFactory(h => h.B, () => ImportedLocusBuilder.BuildLocusWithDna(phenotype.B))
                .WithFactory(h => h.C, () => ImportedLocusBuilder.BuildLocusWithDna(phenotype.C))
                .WithFactory(h => h.DPB1, () => ImportedLocusBuilder.BuildLocusWithDna(phenotype.Dpb1))
                .WithFactory(h => h.DQB1, () => ImportedLocusBuilder.BuildLocusWithDna(phenotype.Dqb1))
                .WithFactory(h => h.DRB1, () => ImportedLocusBuilder.BuildLocusWithDna(phenotype.Drb1));

        private static Builder<ImportedHla> BuildWithSameHlaAtAllLoci(string dna) =>
            Builder<ImportedHla>.New
                .WithFactory(h => h.A, () => ImportedLocusBuilder.BuildLocusWithDna(dna))
                .WithFactory(h => h.B, () => ImportedLocusBuilder.BuildLocusWithDna(dna))
                .WithFactory(h => h.C, () => ImportedLocusBuilder.BuildLocusWithDna(dna))
                .WithFactory(h => h.DPB1, () => ImportedLocusBuilder.BuildLocusWithDna(dna))
                .WithFactory(h => h.DQB1, () => ImportedLocusBuilder.BuildLocusWithDna(dna))
                .WithFactory(h => h.DRB1, () => ImportedLocusBuilder.BuildLocusWithDna(dna));
    }
}
