namespace Atlas.Auto.Tests.TestHelpers.InternalModels;

/// <summary>
/// How the results of a repeat search differ from the results Atlas holds for its original search
/// (Atlas RepeatSearchDifferentialCalculator).
/// </summary>
/// <param name="Added">Donors found now that the original results did not have.</param>
/// <param name="Removed">Donors of the original results that no longer match or were deleted.</param>
/// <param name="Updated">Donors found now that the original results already had.</param>
internal record RepeatSearchResultCounts(int Added, int Removed, int Updated);
