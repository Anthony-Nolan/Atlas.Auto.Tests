using Atlas.Auto.Tests.TestHelpers.Attributes;

namespace Atlas.Auto.Tests.Tests.Scoring;

[TestFixture]
[Category(nameof(ScoringHappyPathTests))]
internal class ScoringHappyPathTests : ScoringTestBase
{
    public ScoringHappyPathTests() : base(nameof(ScoringHappyPathTests))
    {
    }

    [Test]
    [TestinyCase(187, coverage: 50)]
    public async Task ScoreBatch_ScoresDonorBatch()
    {
        var steps = GetScoringTestSteps(nameof(ScoreBatch_ScoresDonorBatch));
        await steps.DonorBatchShouldBeScored("score-batch-request.json");
    }

    [Test]
    [TestinyCase(186, coverage: 50)]
    public async Task Score_ScoresDonor()
    {
        var steps = GetScoringTestSteps(nameof(Score_ScoresDonor));
        await steps.DonorShouldBeScored("score-request.json");
    }
}
