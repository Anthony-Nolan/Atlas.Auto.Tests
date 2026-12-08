using Atlas.Auto.Tests.TestHelpers.Attributes;
using Atlas.Auto.Tests.TestHelpers.Builders;
using Atlas.Auto.Tests.TestHelpers.Extensions;
using Atlas.Auto.Tests.TestHelpers.SourceData;
using Atlas.Common.Public.Models.GeneticData;
using Atlas.DonorImport.FileSchema.Models;

namespace Atlas.Auto.Tests.Tests.DonorImport;

[TestFixture]
[Category($"{TestConstants.DonorImportTestTag}_{nameof(DiffModeHappyPathTests)}")]
internal class DiffModeHappyPathTests : DonorImportTestBase
{
    public DiffModeHappyPathTests() : base(nameof(DiffModeHappyPathTests))
    {
    }

    [Test]
    public async Task DonorImport_DiffMode_CreateEditDelete_AppliesUpdates()
    {
        const int donorCount = 2;
        var steps = GetDonorImportTestSteps(nameof(DonorImport_DiffMode_CreateEditDelete_AppliesUpdates));

        var creationUpdates = DonorUpdateBuilder.Default
            .WithValidDnaPhenotype()
            .WithChangeTypes(new[] { ImportDonorChangeType.Create, ImportDonorChangeType.Upsert })
            .Build(donorCount);

        var creationRequest = await steps.ImportDiffDonorFile(creationUpdates);
        await steps.DonorImportShouldHaveBeenSuccessful(creationRequest.FileName, donorCount, 0);

        var createdDonorList = creationUpdates.ToList();
        await steps.CheckDonorStoreCount(creationUpdates.GetExternalDonorCodes(), donorCount);
        await steps.DonorsShouldBeAvailableForSearch(createdDonorList);

        var donorCodes = creationUpdates.GetExternalDonorCodes();

        var editUpdates = DonorUpdateBuilder.Default
            .WithAlternativeDnaAtLocusA()
            .WithChangeTypes(new[] { ImportDonorChangeType.Edit, ImportDonorChangeType.Upsert })
            .WithRecordIds(donorCodes)
            .Build(donorCount);

        var editRequest = await steps.ImportDiffDonorFile(editUpdates);
        await steps.DonorImportShouldHaveBeenSuccessful(editRequest.FileName, donorCount, 0);

        var editedDonorList = editUpdates.ToList();
        await steps.CheckDonorStoreCount(donorCodes, donorCount);
        await steps.MatchingAlgorithmDonorInfoShouldBe(editedDonorList);

        var deletionUpdates = DonorUpdateBuilder.New
            .WithRecordIds(donorCodes)
            .WithChangeType(ImportDonorChangeType.Delete)
            .Build(donorCount);

        var deletionRequest = await steps.ImportDiffDonorFile(deletionUpdates);
        await steps.DonorImportShouldHaveBeenSuccessful(deletionRequest.FileName, donorCount, 0);
        await steps.DonorsShouldNotExist(donorCodes);
    }

    /// <summary>
    /// Create, delete and edit/upsert donors with HLA that needs expanding,
    /// checking each change through donor store, Service Bus and the active matching database.
    /// </summary>
    [Test]
    [ManualTest("QA-1926")]
    [AutoTest("QA-2857")]
    public async Task DonorImport_DiffMode_CreateDeleteUpsertWithExpandedHla_PropagatesUpdates()
    {
        const int donorCount = 3;
        var steps = GetDonorImportTestSteps(nameof(DonorImport_DiffMode_CreateDeleteUpsertWithExpandedHla_PropagatesUpdates));

        // Create
        var creations = DonorUpdateBuilder.Default
            .WithExpandedHlaPhenotype()
            .WithChangeType(ImportDonorChangeType.Create)
            .Build(donorCount)
            .ToList();

        var creationRequest = await steps.ImportDiffDonorFile(creations);
        var creationUploadTime = await steps.DonorImportFileShouldHaveBeenProcessed(creationRequest, donorCount);

        var atlasIds = await steps.DonorStoreShouldHaveExpectedDonors(creations);
        await steps.DonorLogsShouldExist(creations.GetExternalDonorCodes(), exist: true);
        await steps.DonorUpdatesShouldHaveBeenPublished(atlasIds.Values, expectedUpdatesPerDonor: 1);
        await steps.SearchableDonorUpdatesShouldHaveBeenSent(atlasIds, creationUploadTime, isAvailableForSearch: true);
        await steps.DonorsShouldBeAvailableForSearch(creations);
        await steps.DonorManagementLogsShouldHaveBeenUpdated(atlasIds.Values, creationUploadTime);

        // Delete
        var deletedCode = creations[0].RecordId;
        var deletedDonor = new Dictionary<string, int> { [deletedCode] = atlasIds[deletedCode] };
        var deletions = DonorUpdateBuilder.New
            .WithRecordIds([deletedCode])
            .WithChangeType(ImportDonorChangeType.Delete)
            .Build(1)
            .ToList();

        var deletionRequest = await steps.ImportDiffDonorFile(deletions);
        var deletionUploadTime = await steps.DonorImportFileShouldHaveBeenProcessed(deletionRequest, 1);

        await steps.DonorsShouldNotExist([deletedCode]);
        await steps.DonorUpdatesShouldHaveBeenPublished(deletedDonor.Values, expectedUpdatesPerDonor: 2);
        await steps.SearchableDonorUpdatesShouldHaveBeenSent(deletedDonor, deletionUploadTime, isAvailableForSearch: false);
        await steps.DonorManagementLogsShouldHaveBeenUpdated(deletedDonor.Values, deletionUploadTime);

        // Edit existing donor and upsert a new one
        var editedCode = creations[1].RecordId;
        var edit = DonorUpdateBuilder.Default
            .WithExpandedHlaPhenotypeWithAlternativeA2()
            .WithRecordIds([editedCode])
            .WithChangeType(ImportDonorChangeType.Edit)
            .Build();
        var upsert = DonorUpdateBuilder.Default
            .WithExpandedHlaPhenotype()
            .WithChangeType(ImportDonorChangeType.Upsert)
            .Build();
        List<DonorUpdate> upserts = [edit, upsert];

        var upsertRequest = await steps.ImportDiffDonorFile(upserts);
        var upsertUploadTime = await steps.DonorImportFileShouldHaveBeenProcessed(upsertRequest, upserts.Count);

        var upsertedIds = await steps.DonorStoreShouldHaveExpectedDonors(upserts);
        await steps.DonorLogsShouldExist(upserts.GetExternalDonorCodes(), exist: true);
        // The edited donor keeps its creation update, the new one has only this one
        await steps.DonorUpdatesShouldHaveBeenPublished([atlasIds[editedCode]], expectedUpdatesPerDonor: 2);
        await steps.DonorUpdatesShouldHaveBeenPublished([upsertedIds[upsert.RecordId]], expectedUpdatesPerDonor: 1);
        await steps.SearchableDonorUpdatesShouldHaveBeenSent(upsertedIds, upsertUploadTime, isAvailableForSearch: true);
        await steps.MatchingAlgorithmDonorInfoShouldBe(upserts);
        await steps.DonorManagementLogsShouldHaveBeenUpdated(upsertedIds.Values, upsertUploadTime);
    }

    /// <summary>
    /// One donor of QA-2423 Test Data: the locus with NEW and the positions it is at.
    /// </summary>
    private record NewAlleleDonor(Locus Locus, LocusPosition[] NewPositions);

    /// <summary>
    /// QA-2423 Test Data: NEW at one position or at both, at every locus that has matching tables.
    /// DPB1 is not in the list: the matching database has no HLA tables for it.
    /// </summary>
    private static readonly NewAlleleDonor[] NewAlleleDonors =
    [
        new(Locus.A, [LocusPosition.One]),
        new(Locus.B, [LocusPosition.One, LocusPosition.Two]),
        new(Locus.C, [LocusPosition.One]),
        new(Locus.Dqb1, [LocusPosition.Two]),
        new(Locus.Drb1, [LocusPosition.One, LocusPosition.Two]),
    ];

    /// <summary>
    /// QA-2962: donors with a NEW allele, created through a Diff file without a data refresh, reach the active matching
    /// database: NEW is stored as an HLA name with no P groups, every known allele of the donor keeps its P groups.
    /// </summary>
    [Test]
    [ManualTest("QA-2423")]
    [AutoTest("QA-2962")]
    public async Task DonorImport_DiffMode_NewAllele_HasNoPGroupsInMatching()
    {
        var steps = GetDonorImportTestSteps(nameof(DonorImport_DiffMode_NewAllele_HasNoPGroupsInMatching));

        // One file with a donor per locus, each with NEW at that locus only
        var creations = NewAlleleDonors
            .Select(donor => DonorUpdateBuilder.Default
                .WithHla(ImportedHlaBuilder.NewAllelePhenotype(donor.Locus, donor.NewPositions))
                .WithChangeType(ImportDonorChangeType.Create)
                .Build())
            .ToList();

        var request = await steps.ImportDiffDonorFile(creations);
        await steps.DonorImportFileShouldHaveBeenProcessed(request, creations.Count);

        // NEW is accepted as it is: the donor store and the matching Donors table keep it as in the file
        var atlasIds = await steps.DonorStoreShouldHaveExpectedDonors(creations);
        await steps.DonorsShouldBeAvailableForSearch(creations);

        // Matching tables: NEW has no P groups, so a search cannot match on it; every other allele has P groups
        foreach (var (donor, creation) in NewAlleleDonors.Zip(creations))
        {
            await steps.NewAlleleShouldHaveNoPGroups(atlasIds[creation.RecordId], donor.Locus, donor.NewPositions);
        }
    }
}
