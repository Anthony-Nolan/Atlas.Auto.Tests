namespace Atlas.Auto.Tests.TestHelpers.Attributes;

/// <summary>
/// Links an automated test to the manual case in Testiny it automates, e.g. <c>[TestinyCase(252)]</c> for TC-252.
/// With it the "Testiny results" stage of the pipeline finds the case to update (pipeline/Publish-TestinyResults.ps1).
/// Shows up as the "TestinyCase" property in test results and can be used in filters: <c>--filter "TestinyCase=252"</c>.
/// </summary>
[AttributeUsage(AttributeTargets.Method | AttributeTargets.Class, AllowMultiple = true, Inherited = true)]
internal class TestinyCaseAttribute : PropertyAttribute
{
    public const string PropertyName = "TestinyCase";
    /// <summary>Value: "case id:percent". Written only for a partly covered case.</summary>
    public const string CoveragePropertyName = "TestinyCoverage";
    private const int FullCoverage = 100;

    /// <param name="caseId">The number of the Testiny case, without "TC-".</param>
    /// <param name="coverage">
    /// How much of the case all its automated tests check together, in percent, roughly: write the same number on each of them.
    /// Above 85 the pipeline writes the result to the case: what is not covered is minor. At 85 or below it only adds a
    /// comment and never changes the status: the rest is still checked by hand.
    /// </param>
    public TestinyCaseAttribute(int caseId, int coverage = FullCoverage) : base(PropertyName, caseId.ToString())
    {
        if (coverage is < 1 or > FullCoverage)
            throw new ArgumentOutOfRangeException(nameof(coverage), coverage, $"TC-{caseId}: coverage is 1 to {FullCoverage} percent");

        if (coverage < FullCoverage)
            Properties.Add(CoveragePropertyName, $"{caseId}:{coverage}");
    }
}
