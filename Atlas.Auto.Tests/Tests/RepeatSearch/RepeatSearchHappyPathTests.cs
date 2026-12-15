using Atlas.Auto.Tests.TestHelpers.Attributes;
using Atlas.Auto.Tests.TestHelpers.Builders;
using Atlas.Auto.Tests.TestHelpers.InternalModels;
using Atlas.Auto.Tests.TestHelpers.TestSteps;
using Atlas.DonorImport.FileSchema.Models;
using FluentAssertions;
using System.Runtime.CompilerServices;

namespace Atlas.Auto.Tests.Tests.RepeatSearch;

[TestFixture]
[Category(nameof(RepeatSearchHappyPathTests))]
internal class RepeatSearchHappyPathTests : RepeatSearchTestBase
{
    private const string TestCategoryPrefix = nameof(RepeatSearchHappyPathTests);

    public RepeatSearchHappyPathTests() : base(TestCategoryPrefix)
    {
    }

    [Category($"{TestCategoryPrefix}_Adult")]
    [TestCaseSource(nameof(Cases))]
    [TestinyCase(192, coverage: 75)]
    public async Task RepeatSearch_Donor_10_10_IdentifiedExpectedChanges(bool? parallelMatchPrediction)
    {
        await RunRepeatSearch(
            donorType: ImportDonorType.Adult,
            requestFileName: "search-request-donor-10_10.json",
            parallelMatchPrediction: parallelMatchPrediction);
    }

    [Category($"{TestCategoryPrefix}_Cord")]
    [TestCaseSource(nameof(Cases))]
    [TestinyCase(192, coverage: 75)]
    public async Task RepeatSearch_Cord_4_8_IdentifiedExpectedChanges(bool? parallelMatchPrediction)
    {
        await RunRepeatSearch(
            donorType: ImportDonorType.Cord,
            requestFileName: "search-request-cord-4_8.json",
            parallelMatchPrediction: parallelMatchPrediction);
    }

    /// <summary>
    /// QA-2964: a successful repeat search is tracked like a new search, under the repeat search ID: the original search
    /// ID and cut-off date, the counts of added, removed and updated results, one successful matching attempt and match
    /// prediction, and the original search ID on every search tracking event.
    /// </summary>
    [Category($"{TestCategoryPrefix}_Adult")]
    [TestCase(true, TestName = "{m} (new)")]
    [TestCase(false, TestName = "{m} (old)")]
    [TestinyCase(255)]
    [AutoTest("QA-2964")]
    public async Task RepeatSearch_Donor_10_10_TracksSuccessfulRepeatSearch(bool parallelMatchPrediction)
    {
        // No test-level retry: a search tracking failure that happens only sometimes is still a bug
        var steps = GetRepeatSearchTestSteps(nameof(RepeatSearch_Donor_10_10_TracksSuccessfulRepeatSearch));
        const string requestFileName = "search-request-donor-10_10.json";

        // Original search: finds the matching donors, not the other one
        var firstDonors = await CreateFirstDonors(steps, ImportDonorType.Adult);
        var stillMatchingDonor = await steps.CreateDonor(ImportDonorType.Adult, ImportedHlaBuilder.SearchTestPhenotype);
        var (originalSearchId, originalDonors) = await steps.OriginalSearchShouldHaveFoundDonors(
            requestFileName, firstDonors, parallelMatchPrediction);
        originalDonors.Should().Contain(stillMatchingDonor,
            "original search {0} should find the donor that still matches after the cut-off", originalSearchId);

        // After the cut-off: the first two donors swap HLA, a new matching donor is added, and the still matching donor
        // is edited without an HLA change (a repeat search only searches donors edited after its cut-off)
        var searchCutOff = DateTimeOffset.UtcNow;
        var donorChanges = await ApplyDonorChanges(steps, ImportDonorType.Adult, firstDonors);
        await steps.EditDonorEthnicity(stillMatchingDonor, ImportDonorType.Adult, ImportedHlaBuilder.SearchTestPhenotype);

        // Repeat search finds the changes and sends its final results
        var repeatSearchId = await steps.SubmitRepeatSearchRequest(
            requestFileName, originalSearchId, searchCutOff, parallelMatchPrediction);
        var repeatCounts = await steps.RepeatMatchingShouldHaveFoundChanges(
            repeatSearchId, originalSearchId, originalDonors, donorChanges, stillMatchingDonors: [stillMatchingDonor]);
        await steps.RepeatSearchShouldHaveSucceeded(repeatSearchId, originalSearchId);

        await steps.RepeatSearchShouldHaveBeenTracked(repeatSearchId, expectedSearchCriteria: "10/10", repeatCounts);
    }

    private async Task RunRepeatSearch(
        ImportDonorType donorType,
        string requestFileName,
        bool? parallelMatchPrediction,
        [CallerMemberName] string callerName = "")
    {
        await ExecuteWithRetry(async () =>
        {
            var steps = GetRepeatSearchTestSteps(callerName);
            await RunRepeatSearchTests(steps, donorType, requestFileName, parallelMatchPrediction);
        });
    }

    private static async Task RunRepeatSearchTests(
        RepeatSearchTestSteps steps,
        ImportDonorType donorType,
        string requestFileName,
        bool? parallelMatchPrediction)
    {
        var firstDonors = await CreateFirstDonors(steps, donorType);
        var searchId = await steps.OriginalSearchShouldOnlyReturnExpectedDonors(requestFileName, firstDonors, parallelMatchPrediction);

        var timeBeforeDonorChanges = DateTimeOffset.UtcNow;
        var donorChanges = await ApplyDonorChanges(steps, donorType, firstDonors);
        await RepeatSearchShouldIdentifyExpectedChanges(steps, requestFileName, searchId, timeBeforeDonorChanges, donorChanges, parallelMatchPrediction);

        timeBeforeDonorChanges = DateTimeOffset.UtcNow;
        donorChanges = await DeleteDonors(steps, donorChanges.NewlyMatching);
        await RepeatSearchShouldIdentifyExpectedChanges(steps, requestFileName, searchId, timeBeforeDonorChanges, donorChanges, parallelMatchPrediction);
    }

    private static async Task<DonorChanges> CreateFirstDonors(
        RepeatSearchTestSteps steps,
        ImportDonorType donorType)
    {
        var nonMatchingDonor = await steps.CreateDonor(donorType, ImportedHlaBuilder.ValidDnaPhenotype);
        var matchingDonor = await steps.CreateDonor(donorType, ImportedHlaBuilder.SearchTestPhenotype);
        return new DonorChanges
        {
            NoLongerMatching = new[] { nonMatchingDonor },
            NewlyMatching = new[] { matchingDonor }
        };
    }

    private static async Task<DonorChanges> ApplyDonorChanges(
        RepeatSearchTestSteps steps,
        ImportDonorType donorType,
        DonorChanges originalDonorChanges)
    {
        foreach (var donorCode in originalDonorChanges.NewlyMatching)
        {
            await steps.EditDonorHla(donorCode, donorType, ImportedHlaBuilder.ValidDnaPhenotype);
        }

        foreach (var donorCode in originalDonorChanges.NoLongerMatching)
        {
            await steps.EditDonorHla(donorCode, donorType, ImportedHlaBuilder.SearchTestPhenotype);
        }

        var newMatchingDonor = await steps.CreateDonor(donorType, ImportedHlaBuilder.SearchTestPhenotype);

        return new DonorChanges
        {
            NoLongerMatching = originalDonorChanges.NewlyMatching,
            NewlyMatching = originalDonorChanges.NoLongerMatching.Append(newMatchingDonor).ToList()
        };
    }

    private static async Task<DonorChanges> DeleteDonors(
        RepeatSearchTestSteps steps,
        IReadOnlyCollection<string> donors)
    {
        await steps.DeleteDonors(donors);

        return new DonorChanges
        {
            NoLongerMatching = donors,
            NewlyMatching = new List<string>()
        };
    }

    private static async Task RepeatSearchShouldIdentifyExpectedChanges(
        RepeatSearchTestSteps steps,
        string searchRequestFileName,
        string originalSearchId,
        DateTimeOffset searchCutOff,
        DonorChanges donorChanges,
        bool? parallelMatchPrediction)
    {
        var repeatRunId = await steps.SubmitRepeatSearchRequest(searchRequestFileName, originalSearchId, searchCutOff, parallelMatchPrediction);
        await steps.RepeatMatchingShouldHaveIdentifiedExpectedChanges(repeatRunId, originalSearchId, donorChanges);
        await steps.RepeatSearchShouldHaveIdentifiedExpectedChanges(repeatRunId, originalSearchId, donorChanges);
    }
}
