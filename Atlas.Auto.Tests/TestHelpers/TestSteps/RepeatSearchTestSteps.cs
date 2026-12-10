using Atlas.Auto.Tests.TestHelpers.Assertions;
using Atlas.Auto.Tests.TestHelpers.Data.Entities;
using Atlas.Auto.Tests.TestHelpers.Assertions.Search;
using Atlas.Auto.Tests.TestHelpers.Extensions;
using Atlas.Auto.Tests.TestHelpers.InternalModels;
using Atlas.Auto.Tests.TestHelpers.Services;
using Atlas.Auto.Tests.TestHelpers.Settings;
using Atlas.Auto.Tests.TestHelpers.SourceData;
using LochNessBuilder;
using Atlas.Client.Models.Search.Requests;
using Atlas.Client.Models.Search.Results;
using Atlas.Client.Models.Search.Results.Matching;
using Atlas.Client.Models.Search.Results.Matching.ResultSet;
using Atlas.Client.Models.Search.Results.ResultSet;
using Atlas.DonorImport.FileSchema.Models;
using Azure.Messaging.ServiceBus;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Atlas.Auto.Tests.TestHelpers.TestSteps;

internal class RepeatSearchTestSteps : SearchTestStepsBase
{
    // The repeat search function takes the start time of a run before it checks the wait (it reads the HLA version and the
    // data refresh record first), so the attempt can start a little before the maximum wait is over
    private static readonly TimeSpan StartBeforeWaitCheck = TimeSpan.FromSeconds(5);

    // From the scheduled time of the last message to the start of its run: Service Bus delivery and the function picking it up.
    // Below FunctionAppTestSettings.ShortWaitInterval, so most of a run one wait interval later fails the check.
    private static readonly TimeSpan DeliveryMargin = TimeSpan.FromSeconds(10);

    private readonly NotificationFetcher<MatchingResultsNotification> _matchingNotificationFetcher;
    private readonly NotificationFetcher<SearchResultsNotification> _searchNotificationFetcher;
    private readonly SearchTestSteps _searchTestSteps;

    /// <summary>Repeat searches this test sent, by repeat search ID.</summary>
    private readonly Dictionary<string, SubmittedSearch> _submittedRepeatSearches = new();

    public RepeatSearchTestSteps(
        IServiceProvider provider,
        SearchTestSteps searchTestSteps,
        DonorImportStepsForSearchTests donorImportSteps,
        ILogger logger,
        string testName)
        : base(provider, donorImportSteps, logger, testName)
    {
        _searchTestSteps = searchTestSteps;
        var sbClient = provider.GetRequiredService<ServiceBusClient>();
        var sbSettings = provider.GetRequiredService<ServiceBusSettings>();
        _matchingNotificationFetcher = new NotificationFetcher<MatchingResultsNotification>(
            sbClient, sbSettings.RepeatSearchMatchingResultsTopic, sbSettings.Subscription,
            _pollyRetry, _retry.FetchMessages, "Fetch repeat matching notification");
        _searchNotificationFetcher = new NotificationFetcher<SearchResultsNotification>(
            sbClient, sbSettings.RepeatSearchResultsTopic, sbSettings.Subscription,
            _pollyRetry, _retry.FetchMessages, "Fetch repeat search notification");
    }

    /// <summary>
    /// The failed attempt started after the wait. The last check before the maximum wait is over publishes the request again
    /// one wait interval ahead, so the run starts between (max wait − <see cref="StartBeforeWaitCheck"/>) and
    /// (max wait + wait interval + <see cref="DeliveryMargin"/>) from the first request.
    /// RepeatSearchSetup sets the short wait of <see cref="FunctionAppTestSettings"/>.
    /// </summary>
    public async Task RepeatMatchingShouldHaveWaitedForOriginalResults(SearchTrackingRequest tracking)
    {
        await SearchTracking.AttemptShouldHaveStartedAfterWait(
            tracking,
            FunctionAppTestSettings.ShortMaxWait - StartBeforeWaitCheck,
            FunctionAppTestSettings.ShortMaxWait + FunctionAppTestSettings.ShortWaitInterval + DeliveryMargin);
    }

    public async Task EditDonorHla(string donorCode, ImportDonorType donorType, Builder<ImportedHla> hlaBuilder)
    {
        await _donorImportSteps.EditDonorHla(donorCode, donorType, hlaBuilder);
    }

    /// <summary>
    /// Same HLA, another ethnicity: the donor still matches, and the repeat search finds it again.
    /// </summary>
    public async Task EditDonorEthnicity(string donorCode, ImportDonorType donorType, Builder<ImportedHla> hlaBuilder)
    {
        await _donorImportSteps.EditDonorEthnicity(donorCode, donorType, hlaBuilder, TestConstants.EditedEthnicity);
    }

    public async Task DeleteDonors(IReadOnlyCollection<string> donorCodes)
    {
        await _donorImportSteps.DeleteDonors(donorCodes);
    }

    public async Task<string> OriginalSearchShouldOnlyReturnExpectedDonors(
        string searchRequestFileName, DonorChanges donorChanges, bool? parallelMatchPrediction = null)
    {
        var response = await _searchTestSteps.SubmitSearchRequest(searchRequestFileName, parallelMatchPrediction);
        await _searchTestSteps.MatchingShouldOnlyReturnExpectedDonors(response.SearchIdentifier, donorChanges);
        return response.SearchIdentifier;
    }

    /// <summary>
    /// Sends the search the repeat search repeats; matching finds the test's matching donors and not the others.
    /// </summary>
    /// <returns>
    /// The search ID and every donor matching found, other tests' donors included: Atlas keeps these as the original
    /// results, and a repeat search counts its changes against them.
    /// </returns>
    public async Task<(string SearchId, IReadOnlyCollection<string> FoundDonors)> OriginalSearchShouldHaveFoundDonors(
        string searchRequestFileName, DonorChanges donors, bool? parallelMatchPrediction)
    {
        var response = await _searchTestSteps.SubmitSearchRequest(searchRequestFileName, parallelMatchPrediction);
        var foundDonors = await _searchTestSteps.MatchingShouldHaveFoundDonors(response.SearchIdentifier);

        foundDonors.Should().Contain(donors.NewlyMatching,
            "original search {0} should find the test's matching donors", response.SearchIdentifier);
        foundDonors.Should().NotContain(donors.NoLongerMatching,
            "original search {0} should not find the test's non-matching donors", response.SearchIdentifier);
        return (response.SearchIdentifier, foundDonors);
    }

    public async Task<string> SubmitRepeatSearchRequest(
        string searchRequestFileName,
        string originalSearchId,
        DateTimeOffset searchCutOff,
        bool? parallelMatchPrediction = null)
    {
        var originalSearchRequest = await SourceDataReader.ReadJsonFile<SearchRequest>(searchRequestFileName);
        originalSearchRequest.ParallelMatchPrediction = parallelMatchPrediction;

        var repeatRequest = new RepeatSearchRequest
        {
            OriginalSearchId = originalSearchId,
            SearchRequest = originalSearchRequest,
            SearchCutoffDate = searchCutOff
        };

        // Taken at every try, so it ends up as the time of the try that was accepted: search tracking stores that one
        var submittedAtUtc = DateTime.UtcNow;
        var response = await _pollyRetry.ExecuteWithRetry(
            async () =>
            {
                submittedAtUtc = DateTime.UtcNow;
                return await _publicApiClient.PostRepeatSearchRequest(repeatRequest);
            },
            _retry.ApiCall, $"Submit repeat search request for original search '{originalSearchId}'");
        var result = AssertNotNull(response, "Repeat search API should have responded");

        result.WasSuccess.Should().BeTrue(
            "Repeat search request should have been accepted but got validation failures: {0}",
            string.Join(", ", result.ValidationFailures.Select(f => f.ErrorMessage)));

        var repeatSearchId = result.Response!.RepeatSearchIdentifier;
        _logger.LogInformation("Repeat search request id: {RepeatSearchIdentifier}", repeatSearchId);

        // Kept for the search tracking check: what was sent is what search tracking should have stored
        _submittedRepeatSearches[repeatSearchId] = new SubmittedSearch(repeatSearchId, originalSearchRequest, submittedAtUtc,
            new SubmittedRepeat(originalSearchId, searchCutOff));
        return repeatSearchId;
    }

    public async Task RepeatMatchingShouldHaveIdentifiedExpectedChanges(
        string repeatSearchId,
        string searchId,
        DonorChanges donorChanges)
    {
        var matchingResultSet = await DownloadRepeatMatchingResultSet(repeatSearchId, searchId);

        ExpectedDonorsShouldNoLongerMatch(matchingResultSet.NoLongerMatchingDonors, donorChanges.NoLongerMatching);

        foreach (var newlyMatchedDonor in donorChanges.NewlyMatching)
        {
            var donorResult = matchingResultSet.GetDonorResult(newlyMatchedDonor);
            await DonorResultShouldBeAsExpected(donorResult, "MatchingResult");
        }
    }

    /// <summary>
    /// Repeat matching found the test's donor changes.
    /// </summary>
    /// <param name="originalDonors">Every donor the original search found: see <see cref="OriginalSearchShouldHaveFoundDonors"/>.</param>
    /// <param name="stillMatchingDonors">
    /// The test's donors that match before the cut-off, were edited after it and still match: Atlas counts them as updated.
    /// </param>
    /// <returns>
    /// How the repeat results differ from the original ones, counted the way Atlas counts them: a donor found again is
    /// updated, any other donor found is added. Other tests change donors the search matches too, so the counts are
    /// taken from the two result sets, not from the test's changes alone. Removed donors are counted from the
    /// no-longer-matching list of the repeat result set: the test cannot see which other donors changed after the cut-off.
    /// </returns>
    public async Task<RepeatSearchResultCounts> RepeatMatchingShouldHaveFoundChanges(
        string repeatSearchId,
        string searchId,
        IReadOnlyCollection<string> originalDonors,
        DonorChanges donorChanges,
        IReadOnlyCollection<string> stillMatchingDonors)
    {
        var matchingResultSet = await DownloadRepeatMatchingResultSet(repeatSearchId, searchId);
        var foundDonors = matchingResultSet.Results.Select(r => r.DonorCode).ToList();

        // The test's donors: new matching ones found, still matching ones found again, others no longer matching
        foundDonors.Should().Contain(donorChanges.NewlyMatching,
            "repeat search {0} should find the donors that match since the cut-off", repeatSearchId);
        foundDonors.Should().Contain(stillMatchingDonors,
            "repeat search {0} should find again the donors that still match", repeatSearchId);
        ExpectedDonorsShouldNoLongerMatch(matchingResultSet.NoLongerMatchingDonors, donorChanges.NoLongerMatching);

        var counts = new RepeatSearchResultCounts(
            Added: foundDonors.Except(originalDonors).Count(),
            Removed: matchingResultSet.NoLongerMatchingDonors.Count(),
            Updated: foundDonors.Intersect(originalDonors).Count());
        _logger.LogInformation("Repeat search {RepeatSearchId}: {Added} added, {Removed} removed, {Updated} updated results",
            repeatSearchId, counts.Added, counts.Removed, counts.Updated);
        return counts;
    }

    /// <summary>
    /// The repeat search sent its final results, without checking what it found: for tests that check something else
    /// about the repeat search.
    /// </summary>
    public async Task RepeatSearchShouldHaveSucceeded(string repeatSearchId, string searchId)
    {
        var notification = await FetchSearchResultsNotification(repeatSearchId, searchId);
        notification.SearchShouldHaveBeenSuccessful();
    }

    /// <summary>
    /// QA-1889: search tracking stored the repeat search like a new search (see
    /// <see cref="SearchTrackingTestSteps.SearchShouldHaveBeenTracked"/>), under the repeat search ID, with the
    /// original search ID and cut-off date, the result counts, and the original search ID on every event.
    /// </summary>
    /// <param name="expectedSearchCriteria">As the request file asks for, e.g. "10/10".</param>
    /// <param name="repeatCounts">From <see cref="RepeatMatchingShouldHaveFoundChanges"/>.</param>
    public async Task RepeatSearchShouldHaveBeenTracked(
        string repeatSearchId, string expectedSearchCriteria, RepeatSearchResultCounts repeatCounts)
    {
        var repeatSearch = GetSubmittedRepeatSearch(repeatSearchId);
        var matchingNotification = await FetchMatchingResultsNotification(repeatSearchId, repeatSearch.Repeat!.OriginalSearchId);
        await SearchTracking.SearchShouldHaveBeenTracked(repeatSearch, expectedSearchCriteria, matchingNotification, repeatCounts);
    }

    public async Task RepeatMatchingShouldHaveFailedValidation(
        string repeatSearchId, string searchId, string expectedValidationError)
    {
        var notification = await FetchMatchingResultsNotification(repeatSearchId, searchId);
        notification.MatchingShouldHaveFailedValidation(expectedValidationError);
    }

    public async Task RepeatSearchShouldHaveIdentifiedExpectedChanges(
        string repeatSearchId,
        string searchId,
        DonorChanges donorChanges)
    {
        var notification = await FetchSearchResultsNotification(repeatSearchId, searchId);
        notification.SearchShouldHaveBeenSuccessful();

        var searchResultSet = await _pollyRetry.ExecuteWithRetry(
            async () => await _blobHelper.DownloadResultSet<RepeatSearchResultSet, SearchResult>(
                notification.BlobStorageContainerName, notification.ResultsFileName, notification.BatchFolderName),
            _retry.FetchResultSet, $"Fetch repeat search result set for repeat search '{repeatSearchId}'");
        AssertNotNull(searchResultSet,
            "Search result set should have been fetched for repeat search");

        ExpectedDonorsShouldNoLongerMatch(searchResultSet!.NoLongerMatchingDonorCodes, donorChanges.NoLongerMatching);

        foreach (var newlyMatchedDonor in donorChanges.NewlyMatching)
        {
            var donorResult = searchResultSet.GetDonorResult(newlyMatchedDonor);
            await DonorResultShouldBeAsExpected(donorResult, "SearchResult");
        }
    }

    public async Task RepeatRequestMissingRequiredInfoShouldReturnValidationErrors()
    {
        var response = await _pollyRetry.ExecuteWithRetry(
            async () => await _publicApiClient.PostRepeatSearchRequest(new RepeatSearchRequest()),
            _retry.ApiCall, "Submit invalid repeat search request (missing required fields)");
        var result = AssertNotNull(response, "Repeat search API should have responded");

        result.WasSuccess.Should().BeFalse(
            "Repeat search request should have been rejected with validation failures but was accepted");

        var validationErrors = result.ValidationFailures.ToList();
        validationErrors.ShouldContain("'Original Search Id' must not be empty.");
        validationErrors.ShouldContain("'Search Cutoff Date' must not be empty.");
    }

    /// <summary>Repeat matching succeeded; returns the result set it stored.</summary>
    private async Task<RepeatMatchingAlgorithmResultSet> DownloadRepeatMatchingResultSet(string repeatSearchId, string searchId)
    {
        var notification = await FetchMatchingResultsNotification(repeatSearchId, searchId);
        notification.MatchingShouldHaveBeenSuccessful();

        var matchingResultSet = await _pollyRetry.ExecuteWithRetry(
            async () => await _blobHelper.DownloadResultSet<RepeatMatchingAlgorithmResultSet, MatchingAlgorithmResult>(
                notification.BlobStorageContainerName, notification.ResultsFileName, notification.BatchFolderName),
            _retry.FetchResultSet, $"Fetch repeat matching result set for repeat search '{repeatSearchId}'");
        return AssertNotNull(matchingResultSet,
            "Matching result set should have been fetched for repeat search");
    }

    private SubmittedSearch GetSubmittedRepeatSearch(string repeatSearchId)
    {
        return _submittedRepeatSearches.TryGetValue(repeatSearchId, out var repeatSearch)
            ? repeatSearch
            : throw new InvalidOperationException(
                $"Repeat search {repeatSearchId} was not sent by {nameof(SubmitRepeatSearchRequest)} of this test, " +
                "so the test does not know what search tracking should have stored.");
    }

    private async Task<MatchingResultsNotification> FetchMatchingResultsNotification(string repeatSearchId, string searchId)
    {
        var notification = await _matchingNotificationFetcher.FetchNotification(
            m => m.RepeatSearchRequestId == repeatSearchId && m.SearchRequestId == searchId,
            $"Repeat search '{repeatSearchId}', original search '{searchId}'");
        return AssertNotNull(notification,
            $"Matching notification should have been received for repeat search {repeatSearchId}");
    }

    private async Task<SearchResultsNotification> FetchSearchResultsNotification(string repeatSearchId, string searchId)
    {
        var notification = await _searchNotificationFetcher.FetchNotification(
            m => m.RepeatSearchRequestId == repeatSearchId && m.SearchRequestId == searchId,
            $"Repeat search '{repeatSearchId}', original search '{searchId}'");
        return AssertNotNull(notification,
            $"Search notification should have been received for repeat search {repeatSearchId}");
    }

    private static void ExpectedDonorsShouldNoLongerMatch(
        IEnumerable<string> noLongerMatchingDonors,
        IEnumerable<string> expectedDonorCodes)
    {
        noLongerMatchingDonors.Should().Contain(expectedDonorCodes,
            "Expected donors should be in the no-longer-matching list");
    }
}
