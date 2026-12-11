using Atlas.Client.Models.Search.Requests;

namespace Atlas.Auto.Tests.TestHelpers.InternalModels;

/// <summary>
/// A search the test sent: what search tracking should have stored about it comes from here.
/// </summary>
/// <param name="SearchIdentifier">Search ID; for a repeat search, the repeat search ID.</param>
/// <param name="Request">The request as the test sent it, before the public API filled in its defaults.</param>
/// <param name="SubmittedAtUtc">Test machine time just before the try that the public API accepted.</param>
/// <param name="Repeat">Null for a new search.</param>
internal record SubmittedSearch(
    string SearchIdentifier, SearchRequest Request, DateTime SubmittedAtUtc, SubmittedRepeat? Repeat = null);

/// <summary>What a repeat search request adds to the search it repeats.</summary>
internal record SubmittedRepeat(string OriginalSearchId, DateTimeOffset SearchCutoffDate);
