using Atlas.Auto.Tests.TestHelpers.Builders;
using Atlas.Auto.Tests.TestHelpers.Extensions;
using Atlas.DonorImport.FileSchema.Models;
using LochNessBuilder;
using Microsoft.Extensions.Logging;

namespace Atlas.Auto.Tests.TestHelpers.TestSteps;

internal class DonorImportStepsForSearchTests
{
    private readonly DonorImportTestSteps _donorImportTestSteps;
    private readonly ILogger _logger;

    public DonorImportStepsForSearchTests(DonorImportTestSteps donorImportTestSteps, ILogger logger)
    {
        _donorImportTestSteps = donorImportTestSteps;
        _logger = logger;
    }

    public async Task<string> CreateDonor(ImportDonorType donorType, Builder<ImportedHla> hlaBuilder)
    {
        _logger.LogInformation("Create test {DonorType}", donorType);

        const int donorCount = 1;
        var donorUpdate = DonorUpdateBuilder.Default
            .WithDonorType(donorType)
            .WithHla(hlaBuilder)
            .WithChangeType(ImportDonorChangeType.Create)
            .Build(donorCount);

        var request = await _donorImportTestSteps.ImportDiffDonorFile(donorUpdate);
        await _donorImportTestSteps.DonorImportShouldHaveBeenSuccessful(request.FileName, donorCount, 0);

        var donorList = donorUpdate.ToList();
        await _donorImportTestSteps.CheckDonorStoreCount(donorUpdate.GetExternalDonorCodes(), donorCount);
        await _donorImportTestSteps.DonorsShouldBeAvailableForSearch(donorList);

        var recordId = donorUpdate.Single().RecordId;
        _logger.LogInformation("Donor record id: {RecordId}", recordId);

        return recordId;
    }

    public async Task EditDonorHla(string donorCode, ImportDonorType donorType, Builder<ImportedHla> hlaBuilder)
    {
        _logger.LogInformation("Edit HLA of test {DonorType} with record id {DonorCode}", donorType, donorCode);

        const int donorCount = 1;
        var donorUpdate = DonorUpdateBuilder.Default
            .WithRecordIds(new[] { donorCode })
            .WithDonorType(donorType)
            .WithHla(hlaBuilder)
            .WithChangeType(ImportDonorChangeType.Edit)
            .Build(donorCount);

        var request = await _donorImportTestSteps.ImportDiffDonorFile(donorUpdate);
        await _donorImportTestSteps.DonorImportShouldHaveBeenSuccessful(request.FileName, donorCount, 0);

        var donorList = donorUpdate.ToList();
        await _donorImportTestSteps.CheckDonorStoreCount(donorUpdate.GetExternalDonorCodes(), donorCount);
        await _donorImportTestSteps.MatchingAlgorithmDonorInfoShouldBe(donorList);
    }

    /// <summary>
    /// Edits a donor without changing anything matching uses: the same HLA, another ethnicity. Matching still records
    /// the update time, so a repeat search with an earlier cut-off searches the donor again.
    /// </summary>
    /// <param name="hlaBuilder">The HLA the donor already has.</param>
    public async Task EditDonorEthnicity(
        string donorCode, ImportDonorType donorType, Builder<ImportedHla> hlaBuilder, string ethnicity)
    {
        _logger.LogInformation("Edit ethnicity of test {DonorType} with record id {DonorCode}", donorType, donorCode);

        const int donorCount = 1;
        var editedAt = DateTimeOffset.UtcNow;
        var donorUpdate = DonorUpdateBuilder.Default
            .WithRecordIds(new[] { donorCode })
            .WithDonorType(donorType)
            .WithHla(hlaBuilder)
            .With(d => d.Ethnicity, ethnicity)
            .WithChangeType(ImportDonorChangeType.Edit)
            .Build(donorCount);

        var request = await _donorImportTestSteps.ImportDiffDonorFile(donorUpdate);
        await _donorImportTestSteps.DonorImportShouldHaveBeenSuccessful(request.FileName, donorCount, 0);
        var atlasIds = await _donorImportTestSteps.DonorStoreShouldHaveExpectedDonors(donorUpdate.ToList());

        // The matching donor info does not change, only the time of its last update: wait for that
        await _donorImportTestSteps.DonorManagementLogsShouldHaveBeenUpdated(atlasIds.Values, editedAt);
    }

    public async Task DeleteDonors(IReadOnlyCollection<string> donorCodes)
    {
        var donorUpdate = DonorUpdateBuilder.Default
            .WithRecordIds(donorCodes)
            .WithChangeType(ImportDonorChangeType.Delete)
            .Build(donorCodes.Count);

        var request = await _donorImportTestSteps.ImportDiffDonorFile(donorUpdate);
        await _donorImportTestSteps.DonorImportShouldHaveBeenSuccessful(request.FileName, donorCodes.Count, 0);
        await _donorImportTestSteps.CheckDonorStoreCount(donorCodes, 0);
        await _donorImportTestSteps.DonorsShouldNotBeAvailableForSearch(donorCodes);
    }
}
