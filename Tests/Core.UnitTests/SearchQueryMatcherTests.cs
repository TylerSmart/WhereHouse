using App.Core.Search;

namespace App.Core.UnitTests;

[TestClass]
public sealed class SearchQueryMatcherTests
{
    [TestMethod]
    public void ScoreEntityMatch_ExactShortCode_RanksHighest()
    {
        var score = SearchQueryMatcher.ScoreEntityMatch(
            "ITM-042",
            "ITM-042",
            "Torque Wrench",
            ["Craftsman", "Garage > Tool Chest"]
        );

        Assert.AreEqual(SearchQueryMatcher.RankExactCode, score);
    }

    [TestMethod]
    public void ScoreEntityMatch_HardwareSynonyms_MatchesBidirectionally()
    {
        var allenForHex = SearchQueryMatcher.ScoreEntityMatch(
            "allen wrench",
            "ITM-010",
            "Metric Hex Key Set",
            ["Bondhus", "Hand Tools"]
        );
        Assert.AreEqual(SearchQueryMatcher.RankSynonymMatch, allenForHex);

        var sheetrockForDrywall = SearchQueryMatcher.ScoreEntityMatch(
            "sheetrock screws",
            "ITM-011",
            "Coarse Thread Drywall Screws",
            ["Hardware"]
        );
        Assert.AreEqual(SearchQueryMatcher.RankSynonymMatch, sheetrockForDrywall);

        var zipTieForCableTie = SearchQueryMatcher.ScoreEntityMatch(
            "zip tie",
            "ITM-012",
            "Nylon Cable Tie 8in",
            ["Electrical"]
        );
        Assert.AreEqual(SearchQueryMatcher.RankSynonymMatch, zipTieForCableTie);
    }

    [TestMethod]
    public void ScoreEntityMatch_TypoTolerance_MatchesWithinBoundedDistance()
    {
        var hammerTypo = SearchQueryMatcher.ScoreEntityMatch(
            "hammaer",
            "ITM-020",
            "16oz Framing Hammer",
            ["Estwing", "Garage"]
        );
        Assert.AreEqual(SearchQueryMatcher.RankFuzzyMatch, hammerTypo);

        var unrelated = SearchQueryMatcher.ScoreEntityMatch(
            "multimeter",
            "ITM-020",
            "16oz Framing Hammer",
            ["Estwing", "Garage"]
        );
        Assert.AreEqual(SearchQueryMatcher.NoMatch, unrelated);
    }

    [TestMethod]
    public void ScoreEntityMatch_AttachmentTextOnlyCheckedWhenProvided()
    {
        var withoutAttachments = SearchQueryMatcher.ScoreEntityMatch(
            "E04",
            "ITM-030",
            "Espresso Machine",
            ["Breville", "Kitchen"]
        );
        Assert.AreEqual(SearchQueryMatcher.NoMatch, withoutAttachments);

        var withAttachments = SearchQueryMatcher.ScoreEntityMatch(
            "E04",
            "ITM-030",
            "Espresso Machine",
            ["Breville", "Kitchen"],
            ["Troubleshooting: Code E04 indicates low water tank sensor."]
        );
        Assert.AreEqual(SearchQueryMatcher.RankAttachmentText, withAttachments);
    }
}
