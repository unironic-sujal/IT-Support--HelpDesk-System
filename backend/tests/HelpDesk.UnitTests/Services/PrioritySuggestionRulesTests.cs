using HelpDesk.Api.Domain.Enums;
using HelpDesk.Api.Infrastructure.Ai;
using HelpDesk.Api.Services.Workflow;
using Xunit;

namespace HelpDesk.UnitTests.Services;

public class PrioritySuggestionRulesTests
{
    private static readonly UrgencyCues None = new(false, false, false, false);

    private static PriorityAdvice? Hardware(Priority current, UrgencyCues cues, int others = 0) =>
        PrioritySuggestionRules.Advise(current, Priority.Medium, Priority.Low, cues, others);

    [Fact]
    public void No_sign_either_way_gives_no_advice() => Assert.Null(Hardware(Priority.Medium, None));

    [Fact]
    public void One_sign_of_urgency_raises_one_step()
    {
        var advice = Hardware(Priority.Medium, None with { BlocksWork = true });

        Assert.Equal(Priority.High, advice!.Target);
        Assert.Equal(["The request says the work is blocked."], advice.Reasons);
    }

    [Fact]
    public void Two_signs_raise_two_steps_and_more_signs_do_not_go_further()
    {
        Assert.Equal(Priority.Critical, Hardware(Priority.Medium, new UrgencyCues(true, true, false, false))!.Target);

        var all = Hardware(Priority.Medium, new UrgencyCues(true, true, true, false), PrioritySuggestionRules.ClusterThreshold)!;
        Assert.Equal(Priority.Critical, all.Target);
        Assert.Equal(4, all.Reasons.Count);
    }

    [Fact]
    public void Several_open_requests_for_the_same_sub_category_count_as_a_sign_only_from_the_threshold()
    {
        Assert.Null(Hardware(Priority.Medium, None, PrioritySuggestionRules.ClusterThreshold - 1));

        var advice = Hardware(Priority.Medium, None, PrioritySuggestionRules.ClusterThreshold)!;
        Assert.Equal(Priority.High, advice.Target);
        Assert.Equal(["3 other open requests for this sub-category were raised in the last 24 hours."], advice.Reasons);
    }

    [Fact]
    public void A_workaround_lowers_one_step_and_cancels_one_sign()
    {
        Assert.Equal(Priority.Low, Hardware(Priority.Medium, None with { HasWorkaround = true })!.Target);
        Assert.Equal(Priority.High, Hardware(Priority.Medium, new UrgencyCues(true, true, false, true))!.Target);
        Assert.Null(Hardware(Priority.Medium, new UrgencyCues(true, false, false, true)));
    }

    [Theory]
    [InlineData(Priority.High)]
    [InlineData(Priority.Critical)]
    public void A_request_that_is_already_that_urgent_or_more_is_left_alone(Priority current) =>
        Assert.Null(Hardware(current, None with { BlocksWork = true }));

    [Fact]
    public void A_request_a_person_made_more_urgent_is_not_lowered_without_a_reason_to_lower()
    {
        Assert.Null(Hardware(Priority.High, None));

        Assert.Equal(Priority.Low, Hardware(Priority.High, None with { HasWorkaround = true })!.Target);
    }

    [Fact]
    public void A_request_a_person_made_less_urgent_is_raised_when_the_signs_say_so() =>
        Assert.Equal(Priority.High, Hardware(Priority.Low, None with { AffectsMany = true })!.Target);

    [Fact]
    public void The_answer_never_goes_below_what_the_sub_category_allows()
    {
        // An outage starts at High and may not be set lower than High.
        Assert.Null(PrioritySuggestionRules.Advise(Priority.High, Priority.High, Priority.High, None with { HasWorkaround = true }, 0));

        // A sub-category that may not go below Medium.
        var advice = PrioritySuggestionRules.Advise(Priority.High, Priority.High, Priority.Medium, None with { HasWorkaround = true }, 0);
        Assert.Equal(Priority.Medium, advice!.Target);
    }

    [Fact]
    public void The_answer_never_goes_above_Critical() =>
        Assert.Null(PrioritySuggestionRules.Advise(Priority.Critical, Priority.High, Priority.High, new UrgencyCues(true, true, true, false), 0));
}
