using HelpDesk.Api.Infrastructure.Ai;
using Xunit;

namespace HelpDesk.UnitTests.Infrastructure;

public class AssigneeReasonsTests
{
    private static AssigneeFacts Facts(int open = 2, int overdue = 0, int resolved = 0, double? rating = null) =>
        new("Candidate A", open, overdue, resolved, rating, true);

    [Theory]
    [InlineData(0, 0, 0, null, "No open requests.")]
    [InlineData(1, 0, 0, null, "1 open request.")]
    [InlineData(3, 0, 0, null, "3 open requests.")]
    [InlineData(2, 1, 0, null, "2 open requests, 1 overdue.")]
    [InlineData(2, 0, 1, null, "2 open requests, 1 similar request resolved in 90 days.")]
    [InlineData(0, 0, 14, 4.6, "No open requests, 14 similar requests resolved in 90 days, rated 4.6 on average.")]
    public void The_sentence_is_made_of_the_numbers_alone(int open, int overdue, int resolved, double? rating, string expected)
    {
        Assert.Equal(expected, AssigneeReasons.Describe(Facts(open, overdue, resolved, rating), 90));
    }

    [Fact]
    public void The_rating_is_written_with_a_point_whatever_the_culture()
    {
        var previous = System.Globalization.CultureInfo.CurrentCulture;
        try
        {
            System.Globalization.CultureInfo.CurrentCulture = new System.Globalization.CultureInfo("de-DE");

            Assert.Contains("rated 4.5 on average", AssigneeReasons.Describe(Facts(rating: 4.5), 90));
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentCulture = previous;
        }
    }

    [Theory]
    [InlineData("Good fit: 2 open requests and 14 similar ones resolved in 90 days.", true)]
    [InlineData("Rated 4.6 on average with 2 open requests.", true)]
    [InlineData("Two open requests and a strong record.", true)]
    [InlineData("Has 7 years of experience with 2 open requests.", false)]
    [InlineData("Rated 4.9 on average.", false)]
    [InlineData("Handled 15 similar requests.", false)]
    public void A_number_that_is_not_one_of_the_facts_makes_the_sentence_unusable(string sentence, bool allowed)
    {
        var facts = Facts(open: 2, resolved: 14, rating: 4.6);

        Assert.Equal(allowed, AssigneeReasons.UsesOnlyGivenNumbers(sentence, facts, 90));
    }

    [Fact]
    public async Task The_rule_based_provider_words_each_candidate_in_order()
    {
        var request = new AssigneeExplainRequest("Hardware", 90, [Facts(0), Facts(3) with { Label = "Candidate B", IsRecommended = false }]);

        var reasons = await new RuleBasedAiProvider().ExplainAssigneeChoiceAsync(request, CancellationToken.None);

        Assert.Equal(["No open requests.", "3 open requests."], reasons);
    }
}
