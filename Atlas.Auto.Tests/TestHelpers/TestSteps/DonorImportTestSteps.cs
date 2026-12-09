using Atlas.Auto.Tests.TestHelpers.Assertions.DonorImport;
using Atlas.Auto.Tests.TestHelpers.Builders;
using Atlas.Auto.Tests.TestHelpers.Data.Entities;
using Atlas.Auto.Tests.TestHelpers.Extensions;
using Atlas.Auto.Tests.TestHelpers.Services;
using Atlas.Auto.Tests.TestHelpers.SourceData;
using Atlas.Auto.Tests.TestHelpers.Workflows;
using Atlas.Client.Models.SupportMessages;
using Atlas.Common.Public.Models.GeneticData;
using Atlas.Common.Public.Models.GeneticData.PhenotypeInfo.TransferModels;
using Atlas.DonorImport.FileSchema.Models;
using DonorImportRequest = Atlas.Auto.Tests.TestHelpers.Data.DonorImportRequest;
using FluentAssertions;
using FluentAssertions.Execution;
using Microsoft.Extensions.Logging;

namespace Atlas.Auto.Tests.TestHelpers.TestSteps;

internal class DonorImportTestSteps
{
    // Names of Atlas code that sends alerts about a donor import file: DonorFileImporter.ImportDonorFile, DonorImportFileParser
    private const string DonorImportOriginator = "ImportDonorFile";
    private const string DonorFileParser = "DonorImportFileParser";

    private readonly DonorImportWorkflow _workflow;
    public ILogger Logger { get; }

    public DonorImportTestSteps(IServiceProvider provider, ILogger logger)
    {
        _workflow = new DonorImportWorkflow(provider, logger);
        Logger = logger;
    }

    public async Task<DonorImportRequest> ImportDiffDonorFile(IEnumerable<DonorUpdate> updates)
    {
        var request = DonorImportRequestBuilder.New.WithDiffModeFile(updates).Build();
        await _workflow.ImportDonorFile(request);
        Logger.LogInformation("Sent donor import file {FileName}", request.FileName);
        return request;
    }

    public async Task<DonorImportRequest> ImportFullDonorFile(IEnumerable<DonorUpdate> updates)
    {
        var request = DonorImportRequestBuilder.New.WithFullModeFile(updates).Build();
        await _workflow.ImportDonorFile(request);
        Logger.LogInformation("Sent donor import file {FileName}", request.FileName);
        return request;
    }

    /// <param name="fileContents">See <see cref="DonorImportRequest.FileContents"/>.</param>
    public async Task<DonorImportRequest> ImportDonorFile(object fileContents)
    {
        var request = DonorImportRequestBuilder.New.WithFileContents(fileContents).Build();
        await _workflow.ImportDonorFile(request);
        Logger.LogInformation("Sent donor import file {FileName}", request.FileName);
        return request;
    }

    public async Task FullModeImportShouldNotBeAllowed()
    {
        var result = await _workflow.IsFullModeImportAllowed();
        result.Should().BeFalse("Full mode import should not be allowed");
    }

    public async Task DonorImportShouldHaveBeenSuccessful(
        string fileName, int expectedDonorCount, int expectedFailedDonorCount)
    {
        var result = await FetchDonorImportResultMessage(fileName);
        result.ImportShouldHaveBeenSuccessful();
        result.ShouldHaveImportedDonorCount(expectedDonorCount);
        result.ShouldHaveFailedDonorCount(expectedFailedDonorCount);
    }

    /// <summary>
    /// File-level checks: upload event, import result message, import history and the number of import failures.
    /// Check what the failures say with <see cref="FailedDonorUpdatesShouldHaveBeenLogged"/>.
    /// </summary>
    /// <returns>Upload time of the file, as recorded by Azure.</returns>
    public async Task<DateTimeOffset> DonorImportFileShouldHaveBeenProcessed(
        DonorImportRequest request, int expectedDonorCount, int expectedFailedDonorCount = 0)
    {
        var fileName = request.FileName;
        var uploadEvent = await _workflow.FetchFileUploadEvent(request);
        uploadEvent.Should().NotBeNull("File upload event should have been published for file {0}", fileName);
        (uploadEvent!.Data?.Url).Should().EndWith(fileName, "File upload event url should point to file {0}", fileName);

        await DonorImportShouldHaveBeenSuccessful(fileName, expectedDonorCount, expectedFailedDonorCount);

        var history = await _workflow.FetchFinishedDonorImportHistory(fileName);
        history.Should().NotBeNull("Donor import history should have been finished for file {0}", fileName);
        using (new AssertionScope())
        {
            history!.FileState.Should().Be(DonorImportHistoryRecord.CompletedState,
                "Import history state for file {0}", fileName);
            // FailureCount counts failed attempts to process the whole file, not failed donors
            history.FailureCount.Should().Be(0, "Import history failure count for file {0}", fileName);
            history.ImportedDonorsCount.Should().Be(expectedDonorCount, "Import history imported donor count for file {0}", fileName);
            history.FailedDonorCount.Should().Be(expectedFailedDonorCount, "Import history failed donor count for file {0}", fileName);
        }

        var failures = await _workflow.GetDonorImportFailures(fileName);
        failures.Should().HaveCount(expectedFailedDonorCount, "Donor import failures logged for file {0}", fileName);

        return uploadEvent.EventTime;
    }

    /// <summary>
    /// The whole file failed and will not be retried: failed import result message and import history.
    /// </summary>
    public async Task DonorImportFileShouldHaveFailed(DonorImportRequest request, string expectedReason)
    {
        var fileName = request.FileName;
        var result = await FetchDonorImportResultMessage(fileName);
        result.ImportShouldHaveFailed();
        (result.FailedImportInfo?.FileFailureDescription).Should().Be(expectedReason,
            "Failure description in the import result for file {0}", fileName);

        var history = await _workflow.FetchFinishedDonorImportHistory(fileName);
        history.Should().NotBeNull("Donor import history should have been finished for file {0}", fileName);
        using (new AssertionScope())
        {
            history!.FileState.Should().Be(DonorImportHistoryRecord.FailedPermanentState,
                "Import history state for file {0}", fileName);
            history.FailureCount.Should().Be(1, "Import history failure count for file {0}", fileName);
            history.ImportedDonorsCount.Should().Be(0, "Import history imported donor count for file {0}", fileName);
        }
    }

    /// <summary>
    /// Alert Atlas raises when it cannot parse a donor import file.
    /// </summary>
    public async Task FileParsingAlertShouldHaveBeenRaised(DonorImportRequest request, string expectedSummary)
    {
        var alert = await _workflow.FetchAlert(expectedSummary, request.UploadedAt);
        alert.Should().NotBeNull(
            "Alert '{0}' should have been raised for file {1}", expectedSummary, request.FileName);

        using (new AssertionScope())
        {
            alert!.Priority.Should().Be(Priority.Medium, "Alert priority");
            // Atlas sends the method name of the donor import as the originator
            alert.Originator.Should().Be(DonorImportOriginator, "Alert originator");
            // Atlas sends the stack trace of the parsing error as the description
            alert.Description.Should().Contain(DonorFileParser, "Alert description should be the parser stack trace");
        }
    }

    public async Task UntrackedDonorDeletionShouldHaveBeenNotified(string externalDonorCode, DateTimeOffset sentSince)
    {
        var notification = await _workflow.FetchUntrackedDonorDeletionNotification(externalDonorCode, sentSince);
        notification.Should().NotBeNull(
            "Untracked donor deletion notification should have been sent for donor {0}", externalDonorCode);

        // Only the untracked donor should be listed, not the donors that were deleted
        notification!.Description.Should().EndWith($"Donor ids: {externalDonorCode}.",
            "Notification should list only untracked donor {0}", externalDonorCode);
    }

    /// <summary>
    /// Only the import result message says the import failed. To check its reason and the import history too, use
    /// <see cref="DonorImportFileShouldHaveFailed"/>.
    /// </summary>
    public async Task ImportResultShouldBeFailed(string fileName)
    {
        var result = await FetchDonorImportResultMessage(fileName);
        result.ImportShouldHaveFailed();
    }

    public async Task CheckDonorStoreCount(IEnumerable<string> externalDonorCodes, int expectedCount)
    {
        var codes = externalDonorCodes.ToList();
        var codeList = string.Join(", ", codes);
        var result = await _workflow.CheckDonorsInDonorStore(codes, expectedCount);
        result.Should().NotBeNull(
            "Donor store should have {0} donor(s) from [{1}]", expectedCount, codeList);
    }

    /// <returns>Atlas ids of the donors, by external donor code.</returns>
    public async Task<IReadOnlyDictionary<string, int>> DonorStoreShouldHaveExpectedDonors(IReadOnlyCollection<DonorUpdate> expectedUpdates)
    {
        var codes = expectedUpdates.GetExternalDonorCodes();
        var result = await _workflow.CheckDonorsInDonorStore(codes, codes.Count);
        result.Should().NotBeNull(
            "Donor store should have donors [{0}]", string.Join(", ", codes));
        result.ShouldHaveExpectedDonors(expectedUpdates);
        return result!.PresentDonors.ToDictionary(d => d.ExternalDonorCode, d => d.AtlasId);
    }

    public async Task DonorLogsShouldExist(IReadOnlyCollection<string> externalDonorCodes, bool exist)
    {
        var expectedCount = exist ? externalDonorCodes.Count : 0;
        var logs = await _workflow.FetchDonorLogs(externalDonorCodes, expectedCount);
        logs.Should().NotBeNull(
            "Donor logs should have {0} record(s) for codes [{1}]", expectedCount, string.Join(", ", externalDonorCodes));
    }

    public async Task DonorUpdatesShouldHaveBeenPublished(IEnumerable<int> atlasIds, int expectedUpdatesPerDonor)
    {
        var donorIds = atlasIds.ToList();
        var updates = await _workflow.FetchPublishedDonorUpdates(donorIds, expectedUpdatesPerDonor);
        updates.Should().NotBeNull(
            "Each of donors [{0}] should have {1} published update(s) in PublishableDonorUpdates",
            string.Join(", ", donorIds), expectedUpdatesPerDonor);
        updates.Should().HaveCount(donorIds.Count * expectedUpdatesPerDonor);
    }

    public async Task SearchableDonorUpdatesShouldHaveBeenSent(
        IReadOnlyDictionary<string, int> atlasIdsByCode, DateTimeOffset publishedSince, bool isAvailableForSearch)
    {
        var donorIds = atlasIdsByCode.Values.ToList();
        var messages = await _workflow.FetchSearchableDonorUpdates(donorIds, publishedSince);
        messages.Should().NotBeNull(
            "Searchable donor updates should have been sent for donor ids [{0}]", string.Join(", ", donorIds));

        using (new AssertionScope())
        {
            messages!.Select(m => m.DonorId).Should().BeEquivalentTo(donorIds,
                "One searchable donor update per donor should have been sent");
            messages.Should().OnlyContain(m => m.IsAvailableForSearch == isAvailableForSearch,
                "IsAvailableForSearch should be {0} for all donors", isAvailableForSearch);

            if (isAvailableForSearch)
            {
                messages.Should().OnlyContain(
                    m => m.SearchableDonorInformation != null
                         && atlasIdsByCode.Contains(new KeyValuePair<string, int>(m.SearchableDonorInformation.ExternalDonorCode, m.DonorId)),
                    "Searchable donor updates should carry the external donor code of donors [{0}]",
                    string.Join(", ", atlasIdsByCode.Keys));
            }
        }
    }

    public async Task DonorManagementLogsShouldHaveBeenUpdated(IEnumerable<int> atlasIds, DateTimeOffset updatedSince)
    {
        var donorIds = atlasIds.ToList();
        var logs = await _workflow.FetchDonorManagementLogs(donorIds, updatedSince);
        logs.Should().NotBeNull(
            "Matching algorithm donor management logs for donor ids [{0}] should have been updated since {1:O}",
            string.Join(", ", donorIds), updatedSince);
    }

    public async Task DonorsShouldBeAvailableForSearch(IReadOnlyCollection<DonorUpdate> expectedUpdates)
    {
        var codes = expectedUpdates.GetExternalDonorCodes();
        var codeList = string.Join(", ", codes);
        var result = await _workflow.CheckDonorsAreAvailableForSearch(codes);
        result.Should().NotBeNull(
            "Matching algorithm should confirm donors [{0}] are available for search", codeList);
        result!.ShouldHaveExpectedDonors(expectedUpdates);
    }

    /// <summary>
    /// A NEW allele cannot be matched, so the matching database keeps it as an HLA name with no P groups, while every
    /// other allele of the donor keeps its P groups (QA-2423). All matching loci are checked, not only the NEW one:
    /// so a locus with NEW at both positions still has its P group table checked on the other donors.
    /// </summary>
    /// <param name="atlasDonorId">Atlas donor id: the DonorId of the matching tables.</param>
    /// <param name="newLocus">The locus that has NEW in the donor file; the other loci have known alleles only.</param>
    /// <param name="newPositions">Positions of <paramref name="newLocus"/> that have NEW; the rest have a known allele.</param>
    public async Task NewAlleleShouldHaveNoPGroups(int atlasDonorId, Locus newLocus, IReadOnlyCollection<LocusPosition> newPositions)
    {
        foreach (var locus in MatchingHlaReader.MatchingLoci)
        {
            await DonorLocusShouldHaveExpectedPGroups(atlasDonorId, locus, locus == newLocus ? newPositions : []);
        }
    }

    /// <summary>
    /// For each matching locus, a donor the last data refresh loaded with NEW at that locus (see
    /// <see cref="MatchingHlaReader.FindDonorLoadedByDataRefreshWithNewAllele"/>).
    /// </summary>
    /// <returns>
    /// Real donors, not test donors, each once: a donor with NEW at two loci can be found for both. Loci the environment
    /// has no such donor for are logged as a warning and left out: their P groups of NEW are checked by
    /// <see cref="NewAlleleNameShouldHaveNoPGroupsAtAnyLocus"/>.
    /// </returns>
    public async Task<IReadOnlyCollection<MatchingAlgorithmDonor>> FindDonorsLoadedByDataRefreshWithNewAllele()
    {
        var donors = new Dictionary<Locus, MatchingAlgorithmDonor>();
        foreach (var locus in MatchingHlaReader.MatchingLoci)
        {
            var donor = await _workflow.FindDonorLoadedByDataRefreshWithNewAllele(locus);
            if (donor is null)
            {
                Logger.LogWarning("No donor loaded by the last data refresh has NEW at {Locus}: environment data, " +
                    "donor matching rows there are not checked (NEW P groups are still counted at every locus)",
                    locus);
                continue;
            }

            Logger.LogInformation("Donor {DonorId} ({ExternalDonorCode}) loaded by the last data refresh has NEW at {Locus}",
                donor.DonorId, donor.ExternalDonorCode, locus);
            donors[locus] = donor;
        }

        var distinctDonors = donors.Values.DistinctBy(d => d.DonorId).ToList();
        Logger.LogInformation("Checking {DonorCount} donor(s) for NEW at {Loci}",
            distinctDonors.Count, string.Join(", ", donors.Keys));
        return distinctDonors;
    }

    /// <summary>
    /// Called when no donor loaded by the last data refresh with NEW was found. After a refresh the matching database
    /// has only the HLA names its donors have, so no NEW name means no donor with NEW: environment data. NEW there
    /// means such donors exist, but none is marked as loaded by the refresh: Atlas changed, not the environment.
    /// </summary>
    public async Task NewAlleleNameShouldBeAbsent()
    {
        var newAlleleNameId = await _workflow.GetNewAlleleNameId();
        newAlleleNameId.Should().BeNull("The matching database has {0}, but no searchable donor with it has " +
            "DonorManagementLogs.SequenceNumberOfLastUpdate = -1: Atlas may no longer write -1 on data refresh (see ATLAS-972), " +
            "or donor management has updated every such donor", HlaTypings.NewAllele);
    }

    /// <summary>
    /// NEW is one HLA name for all loci, and its P groups do not depend on the donor: checked directly at every matching
    /// locus, so a locus with no donor with NEW in the environment is still checked.
    /// </summary>
    public async Task NewAlleleNameShouldHaveNoPGroupsAtAnyLocus()
    {
        var newAlleleNameId = await _workflow.GetNewAlleleNameId();
        newAlleleNameId.Should().NotBeNull("The matching database should have the HLA name {0}: donors with it were found", HlaTypings.NewAllele);

        using (new AssertionScope())
        {
            foreach (var locus in MatchingHlaReader.MatchingLoci)
            {
                var pGroupCount = await _workflow.CountPGroups(newAlleleNameId!.Value, locus);
                pGroupCount.Should().Be(0, "{0} should have no P groups at {1}", HlaTypings.NewAllele, locus);
            }
        }
    }

    /// <summary>
    /// <see cref="NewAlleleShouldHaveNoPGroups(int, Locus, IReadOnlyCollection{LocusPosition})"/> for a donor already
    /// in the matching database: the positions with NEW are taken from its typing in the Donors table, at every matching
    /// locus. The rows are read once, without waiting: data refresh wrote them before the database became active.
    /// </summary>
    public async Task NewAlleleShouldHaveNoPGroups(MatchingAlgorithmDonor donor)
    {
        var hla = donor.GetHla().ToPhenotypeInfo();
        foreach (var locus in MatchingHlaReader.MatchingLoci)
        {
            var positions = await _workflow.ReadMatchingHla(donor.DonorId, locus);

            // C and DQB1 can be untyped in real data (GetHla gives ""): Atlas writes no matching rows for them
            var isUntyped = string.IsNullOrEmpty(hla.GetPosition(locus, LocusPosition.One))
                            && string.IsNullOrEmpty(hla.GetPosition(locus, LocusPosition.Two));
            if (isUntyped)
            {
                positions.Should().BeEmpty("Donor {0} is untyped at {1}, so it should have no matching rows there", donor.DonorId, locus);
                continue;
            }

            var newPositions = new[] { LocusPosition.One, LocusPosition.Two }
                .Where(position => hla.GetPosition(locus, position) == HlaTypings.NewAllele)
                .ToList();
            MatchingHlaShouldHaveExpectedPGroups(donor.DonorId, locus, positions, newPositions);
        }
    }

    /// <summary>
    /// Waits until donor management has written the donor's rows at the locus (a donor just imported), then checks them.
    /// </summary>
    /// <param name="newPositions">Positions that have NEW at this locus: no P groups; the rest must have P groups.</param>
    private async Task DonorLocusShouldHaveExpectedPGroups(int atlasDonorId, Locus locus, IReadOnlyCollection<LocusPosition> newPositions)
    {
        var positions = await _workflow.FetchMatchingHla(atlasDonorId, locus);
        positions.Should().NotBeNull("Donor {0} should have both positions at {1} in the matching database", atlasDonorId, locus);
        MatchingHlaShouldHaveExpectedPGroups(atlasDonorId, locus, positions!, newPositions);
    }

    /// <param name="positions">The donor's matching rows at the locus.</param>
    /// <param name="newPositions">
    /// Positions that have NEW at this locus: no P groups. The rest must have P groups, unless both positions are
    /// null-expressing alleles (see <see cref="HlaTypings.NullExpressingNameDivider"/>): such a pair has none.
    /// </param>
    private static void MatchingHlaShouldHaveExpectedPGroups(
        int atlasDonorId, Locus locus, IReadOnlyCollection<MatchingHla> positions, IReadOnlyCollection<LocusPosition> newPositions)
    {
        // Atlas gives a null-expressing allele the P groups of both positions, so a pair of them has none
        var isNullExpressingPair = positions.Count == 2
                                   && positions.All(p => p.HlaName.Contains(HlaTypings.NullExpressingNameDivider));

        using (new AssertionScope())
        {
            positions.Should().HaveCount(2, "Donor {0} should have one row per position at {1}", atlasDonorId, locus);

            foreach (var position in new[] { LocusPosition.One, LocusPosition.Two })
            {
                var actual = positions.SingleOrDefault(p => p.Position == position);
                actual.Should().NotBeNull("Donor {0} should have {1} {2} in the matching database", atlasDonorId, locus, position);
                if (actual is null) continue;

                if (newPositions.Contains(position))
                {
                    actual.HlaName.Should().Be(HlaTypings.NewAllele, "Donor {0} {1} {2} HLA name", atlasDonorId, locus, position);
                    actual.PGroupCount.Should().Be(0, "NEW at donor {0} {1} {2} should have no P groups", atlasDonorId, locus, position);
                }
                else
                {
                    actual.HlaName.Should().NotBe(HlaTypings.NewAllele, "Donor {0} {1} {2} HLA name", atlasDonorId, locus, position);
                    if (isNullExpressingPair)
                    {
                        actual.PGroupCount.Should().Be(0, "Donor {0} {1} has a pair of null-expressing alleles ({2}), which has no P groups",
                            atlasDonorId, locus, actual.HlaName);
                    }
                    else
                    {
                        // The known allele has P groups, so a missing relation for NEW is not a missing relation for all
                        actual.PGroupCount.Should().BePositive("Donor {0} {1} {2} ({3}) should have P groups",
                            atlasDonorId, locus, position, actual.HlaName);
                    }
                }
            }
        }
    }

    public async Task DonorsShouldNotBeAvailableForSearch(IReadOnlyCollection<string> externalDonorCodes)
    {
        var codeList = string.Join(", ", externalDonorCodes);
        var result = await _workflow.CheckDonorsAreNotAvailableForSearch(externalDonorCodes);
        result.Should().NotBeNull(
            "Matching algorithm should confirm donors [{0}] are NOT available for search", codeList);
        result!.ShouldNotHaveTheseDonors(externalDonorCodes);
    }

    /// <summary>
    /// Not in the donor store and no donor logs.
    /// </summary>
    public async Task DonorsShouldNotBeStored(IReadOnlyCollection<string> externalDonorCodes)
    {
        await CheckDonorStoreCount(externalDonorCodes, 0);
        await DonorLogsShouldExist(externalDonorCodes, exist: false);
    }

    /// <summary>
    /// Not stored and not available for search. Call it once matching has processed the file
    /// (a deletion, or a valid donor from the same file already available for search),
    /// otherwise the search check passes only because matching has not got there yet.
    /// </summary>
    public async Task DonorsShouldNotExist(IReadOnlyCollection<string> externalDonorCodes)
    {
        await DonorsShouldNotBeStored(externalDonorCodes);
        await DonorsShouldNotBeAvailableForSearch(externalDonorCodes);
    }

    public async Task MatchingAlgorithmDonorInfoShouldBe(IReadOnlyCollection<DonorUpdate> expectedUpdates)
    {
        var codeList = string.Join(", ", expectedUpdates.Select(d => d.RecordId));
        var result = await _workflow.CheckDonorInfoInMatchingAlgorithmIsAsExpected(expectedUpdates);
        result.Should().NotBeNull(
            "Donor info in matching algorithm should match expected for codes [{0}]", codeList);
    }

    public async Task FullModeImportAlertShouldHaveBeenRaised(string fileName)
    {
        var alert = await _workflow.FetchFailedFileAlert(fileName);
        alert.Should().NotBeNull(
            "File failure alert should have been received for file {0}", fileName);
        alert!.Summary.Should().ContainEquivalentOf("full mode is not allowed");
    }

    public async Task HlaExpansionFailureShouldBeReportedFor(string donorCode, string invalidHlaName)
    {
        var alert = await _workflow.FetchHlaExpansionFailureAlert();
        alert.Should().NotBeNull("HLA expansion failure alert should have been received");

        var failures = await _workflow.FetchHlaExpansionFailuresForDonor(donorCode);
        failures.Should().NotBeNull(
            "HLA expansion failures should have been reported for donor {0}", donorCode);
        failures!.ShouldContainFailureFor(donorCode, invalidHlaName);
    }

    public async Task FailedDonorUpdatesShouldHaveBeenLogged(
        string fileName, IEnumerable<DonorImportFailure> expectedFailures)
    {
        var failures = await _workflow.FetchDonorImportFailures(fileName);
        failures.Should().NotBeNull(
            "Donor import failures should have been logged for file {0}", fileName);

        using (new AssertionScope())
        {
            var expectedList = expectedFailures.ToList();
            failures!.Should().HaveCount(expectedList.Count,
                "Failed update count for file {0} should be {1} but was {2}",
                fileName, expectedList.Count, failures!.Count);
            failures.Should().BeEquivalentTo(expectedList,
                options => options.Excluding(f => f.Id).Excluding(f => f.UpdateFile).Excluding(f => f.FailureTime),
                "Failed updates for file {0} should match expected", fileName);
        }
    }

    private async Task<DonorImportMessage> FetchDonorImportResultMessage(string fileName)
    {
        var result = await _workflow.FetchResultMessage(fileName);
        result.Should().NotBeNull(
            "Import result message should have been received for file {0}", fileName);

        Logger.LogInformation(
            "Import result for {FileName}: WasSuccessful={WasSuccessful}, ImportedDonorCount={ImportedCount}, FailedDonorCount={FailedCount}",
            result!.FileName, result.WasSuccessful,
            result.SuccessfulImportInfo?.ImportedDonorCount,
            result.SuccessfulImportInfo?.FailedDonorCount);

        return result;
    }

}
