using HelpDesk.Api.Common.Errors;
using HelpDesk.Api.Domain.Constants;
using HelpDesk.Api.Domain.Entities;
using HelpDesk.Api.Domain.Enums;
using HelpDesk.Api.Dtos;
using HelpDesk.Api.Infrastructure.Ai;
using HelpDesk.Api.Services;
using Microsoft.EntityFrameworkCore;
using Moq;
using Xunit;
using static HelpDesk.UnitTests.Services.WorkflowTestHost;

namespace HelpDesk.UnitTests.Services;

public class AssigneeSuggestionServiceTests
{
    private const int Hardware = 1;

    private sealed class Rig(WorkflowTestHost host, Mock<IAiService> ai, Mock<IAiFeatures> features, AssigneeSuggestionService sut)
    {
        public WorkflowTestHost Host { get; } = host;

        public Mock<IAiService> Ai { get; } = ai;

        public Mock<IAiFeatures> Features { get; } = features;

        public List<AssigneeExplainRequest> Received { get; } = [];

        public Task<AssigneeSuggestionsDto> SuggestAsync(int requestId, int actor = Asha, string role = Roles.Admin) =>
            sut.SuggestAsync(actor, role, requestId, CancellationToken.None);
    }

    private static async Task<Rig> CreateAsync(bool featureOn = true, bool fromModel = false)
    {
        var host = await WorkflowTestHost.CreateAsync();
        var ai = new Mock<IAiService>();
        var features = new Mock<IAiFeatures>();
        features.SetupGet(item => item.AssigneeSuggestionEnabled).Returns(featureOn);
        var sut = new AssigneeSuggestionService(host.Db, ai.Object, features.Object, new AiInteractionLog(host.Db, host.Clock), host.Clock);
        var rig = new Rig(host, ai, features, sut);
        ai.Setup(item => item.ExplainAssigneeChoiceAsync(It.IsAny<AssigneeExplainRequest>(), It.IsAny<CancellationToken>()))
            .Callback((AssigneeExplainRequest request, CancellationToken _) => rig.Received.Add(request))
            .ReturnsAsync((AssigneeExplainRequest request, CancellationToken _) => fromModel
                ? new AiResult<IReadOnlyList<string>>(request.Candidates.Select(candidate => $"A good fit: {candidate.OpenRequests} open.").ToList(), false, "Gemini")
                : new AiResult<IReadOnlyList<string>>(request.Candidates.Select(candidate => AssigneeReasons.Describe(candidate, request.Days)).ToList(), true, RuleBasedAiProvider.Name));
        return rig;
    }

    private static async Task LinkAsync(Rig rig, params int[] assigneeIds)
    {
        foreach (var id in assigneeIds)
        {
            rig.Host.Db.AssigneeSubCategories.Add(new AssigneeSubCategory { AssigneeId = id, SubCategoryId = Hardware, CreatedAt = rig.Host.Clock.GetUtcNow() });
        }

        await rig.Host.Db.SaveChangesAsync();
    }

    /// <summary>A request nobody holds yet, the one the Admin is about to assign.</summary>
    private static Task<int> OpenRequestAsync(Rig rig) => rig.Host.RaiseHardwareAsync(assigneeId: null);

    private static async Task GiveOpenWorkAsync(Rig rig, int assigneeId, int count)
    {
        for (var index = 0; index < count; index++)
        {
            await rig.Host.RaiseHardwareAsync(assigneeId);
        }
    }

    [Fact]
    public async Task When_the_feature_is_off_there_is_nothing_to_ask()
    {
        var rig = await CreateAsync(featureOn: false);
        var id = await OpenRequestAsync(rig);

        await Assert.ThrowsAsync<NotFoundException>(() => rig.SuggestAsync(id));
        rig.Ai.Verify(item => item.ExplainAssigneeChoiceAsync(It.IsAny<AssigneeExplainRequest>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task A_missing_request_is_not_found()
    {
        var rig = await CreateAsync();

        await Assert.ThrowsAsync<NotFoundException>(() => rig.SuggestAsync(9999));
    }

    [Fact]
    public async Task Only_an_admin_may_ask_and_a_person_who_cannot_see_the_request_is_told_it_does_not_exist()
    {
        var rig = await CreateAsync();
        var id = await rig.Host.RaiseHardwareAsync(Sam);

        await Assert.ThrowsAsync<ForbiddenException>(() => rig.SuggestAsync(id, Ravi, Roles.Requester));
        await Assert.ThrowsAsync<ForbiddenException>(() => rig.SuggestAsync(id, Sam, Roles.Assignee));
        await Assert.ThrowsAsync<NotFoundException>(() => rig.SuggestAsync(id, Priya, Roles.Requester));
        await Assert.ThrowsAsync<NotFoundException>(() => rig.SuggestAsync(id, Neha, Roles.Assignee));
        rig.Ai.Verify(item => item.ExplainAssigneeChoiceAsync(It.IsAny<AssigneeExplainRequest>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task A_resolved_request_cannot_be_assigned_so_there_is_nothing_to_suggest()
    {
        var rig = await CreateAsync();
        var id = await rig.Host.RaiseHardwareAsync(Sam);
        await rig.Host.StartAsync(id);
        await rig.Host.ResolveAsync(id);

        await Assert.ThrowsAsync<ConflictException>(() => rig.SuggestAsync(id));
    }

    [Fact]
    public async Task The_person_with_the_fewest_open_requests_is_the_pick_and_the_ranking_follows_the_workload()
    {
        var rig = await CreateAsync();
        await LinkAsync(rig, Sam, Neha);
        await GiveOpenWorkAsync(rig, Sam, 2);
        await GiveOpenWorkAsync(rig, Neha, 1);
        var id = await OpenRequestAsync(rig);

        var answer = await rig.SuggestAsync(id);

        Assert.Equal(Neha, answer.RecommendedAssigneeId);
        Assert.Equal([Neha, Sam], answer.Candidates.Select(item => item.AssigneeId));
        Assert.Equal([1, 2], answer.Candidates.Select(item => item.Rank));
        Assert.Equal([true, false], answer.Candidates.Select(item => item.IsRecommended));
        Assert.Equal([1, 2], answer.Candidates.Select(item => item.OpenRequests));
        Assert.Null(answer.Note);
    }

    [Fact]
    public async Task With_the_same_workload_fewer_overdue_requests_win()
    {
        var rig = await CreateAsync();
        await LinkAsync(rig, Sam, Neha);
        var samsRequest = await rig.Host.RaiseHardwareAsync(Sam);
        await rig.Host.RaiseHardwareAsync(Neha);
        (await rig.Host.Db.Requests.SingleAsync(item => item.Id == samsRequest)).SlaDueAt = rig.Host.Clock.GetUtcNow().AddHours(-3);
        await rig.Host.Db.SaveChangesAsync();
        var id = await OpenRequestAsync(rig);

        var answer = await rig.SuggestAsync(id);

        Assert.Equal(Neha, answer.RecommendedAssigneeId);
        Assert.Equal(1, answer.Candidates.Single(item => item.AssigneeId == Sam).OverdueRequests);
        Assert.Equal(0, answer.Candidates.Single(item => item.AssigneeId == Neha).OverdueRequests);
    }

    [Fact]
    public async Task With_the_same_workload_the_one_who_resolved_more_similar_requests_lately_wins()
    {
        var rig = await CreateAsync();
        await LinkAsync(rig, Sam, Neha);
        var done = await rig.Host.RaiseHardwareAsync(Neha);
        await rig.Host.StartAsync(done, Neha);
        await rig.Host.ResolveAsync(done, Neha);
        var id = await OpenRequestAsync(rig);

        var answer = await rig.SuggestAsync(id);

        Assert.Equal(Neha, answer.RecommendedAssigneeId);
        Assert.Equal(1, answer.Candidates.Single(item => item.AssigneeId == Neha).ResolvedSimilar);
    }

    [Fact]
    public async Task Resolved_work_older_than_the_window_does_not_count()
    {
        var rig = await CreateAsync();
        await LinkAsync(rig, Sam, Neha);
        var done = await rig.Host.RaiseHardwareAsync(Neha);
        await rig.Host.StartAsync(done, Neha);
        await rig.Host.ResolveAsync(done, Neha);
        rig.Host.Clock.Advance(TimeSpan.FromDays(AssigneeSuggestionService.WindowDays + 1));
        var id = await OpenRequestAsync(rig);

        var answer = await rig.SuggestAsync(id);

        Assert.Equal(0, answer.Candidates.Single(item => item.AssigneeId == Neha).ResolvedSimilar);
    }

    [Fact]
    public async Task Ratings_count_only_once_there_are_enough_of_them_to_mean_something()
    {
        var rig = await CreateAsync();
        await LinkAsync(rig, Sam, Neha);
        var rated = new List<int>();
        for (var index = 0; index < 3; index++)
        {
            var done = await rig.Host.RaiseHardwareAsync(Sam);
            await rig.Host.StartAsync(done);
            await rig.Host.ResolveAsync(done);
            rated.Add(done);
        }

        rig.Host.Db.RequestRatings.AddRange(
            new RequestRating { RequestId = rated[0], Score = 5, RatedAt = rig.Host.Clock.GetUtcNow() },
            new RequestRating { RequestId = rated[1], Score = 4, RatedAt = rig.Host.Clock.GetUtcNow() });
        await rig.Host.Db.SaveChangesAsync();
        var id = await OpenRequestAsync(rig);

        var few = await rig.SuggestAsync(id);
        Assert.Equal(2, few.Candidates.Single(item => item.AssigneeId == Sam).RatingCount);
        Assert.Null(few.Candidates.Single(item => item.AssigneeId == Sam).AverageRating);

        rig.Host.Db.RequestRatings.Add(new RequestRating { RequestId = rated[2], Score = 4, RatedAt = rig.Host.Clock.GetUtcNow() });
        await rig.Host.Db.SaveChangesAsync();

        var enough = await rig.SuggestAsync(id);
        Assert.Equal(4.3, enough.Candidates.Single(item => item.AssigneeId == Sam).AverageRating);
    }

    [Fact]
    public async Task Someone_who_is_not_linked_or_not_available_follows_and_is_never_the_pick()
    {
        var rig = await CreateAsync();
        await LinkAsync(rig, Sam);
        (await rig.Host.Db.Users.SingleAsync(user => user.Id == Neha)).IsAvailable = false;
        await rig.Host.Db.SaveChangesAsync();
        await GiveOpenWorkAsync(rig, Sam, 3);
        var id = await OpenRequestAsync(rig);

        var answer = await rig.SuggestAsync(id);

        Assert.Equal(Sam, answer.RecommendedAssigneeId);
        Assert.Equal([Sam, Neha], answer.Candidates.Select(item => item.AssigneeId));
        var neha = answer.Candidates.Single(item => item.AssigneeId == Neha);
        Assert.False(neha.IsRecommended);
        Assert.False(neha.IsAvailable);
        Assert.False(neha.LinkedToSubCategory);
        Assert.Null(neha.Reason);
    }

    [Fact]
    public async Task When_nobody_can_take_it_there_is_no_pick_no_model_call_and_no_count()
    {
        var rig = await CreateAsync();
        var id = await OpenRequestAsync(rig);

        var answer = await rig.SuggestAsync(id);

        Assert.Null(answer.RecommendedAssigneeId);
        Assert.Null(answer.InteractionId);
        Assert.Contains("Nobody else is available and linked to Hardware", answer.Note);
        Assert.Equal(2, answer.Candidates.Count);
        Assert.All(answer.Candidates, item => Assert.False(item.IsRecommended));
        rig.Ai.Verify(item => item.ExplainAssigneeChoiceAsync(It.IsAny<AssigneeExplainRequest>(), It.IsAny<CancellationToken>()), Times.Never);
        Assert.Empty(await rig.Host.Db.AiInteractions.ToListAsync());
    }

    [Fact]
    public async Task Someone_who_asked_to_have_it_taken_off_them_is_not_picked_for_it_again()
    {
        var rig = await CreateAsync();
        await LinkAsync(rig, Sam, Neha);
        var id = await rig.Host.RaiseHardwareAsync(Sam);
        await rig.Host.ReassignAsks.AskAsync(Sam, Roles.Assignee, id, new ReassignAskDto("I do not know this model.", null), CancellationToken.None);
        await rig.Host.Workflow.AssignAsync(Asha, Roles.Admin, id, new AssignRequestDto(Neha, null), CancellationToken.None);

        var answer = await rig.SuggestAsync(id);

        Assert.Null(answer.RecommendedAssigneeId);
        Assert.Contains("asked before to have this request taken off them", answer.Note);
        Assert.True(answer.Candidates.Single(item => item.AssigneeId == Sam).HandedBack);
        Assert.False(answer.Candidates.Single(item => item.AssigneeId == Neha).HandedBack);

        // Only this request: for any other, they are as good a choice as before.
        var other = await rig.Host.RaiseHardwareAsync(Neha);
        Assert.Equal(Sam, (await rig.SuggestAsync(other)).RecommendedAssigneeId);
    }

    [Fact]
    public async Task When_there_is_no_pick_the_note_says_why()
    {
        var rig = await CreateAsync();
        var id = await OpenRequestAsync(rig);
        Assert.Contains("link another Assignee to it on the Assignee Routing page", (await rig.SuggestAsync(id)).Note);

        await LinkAsync(rig, Neha);
        (await rig.Host.Db.Users.SingleAsync(user => user.Id == Neha)).IsAvailable = false;
        await rig.Host.Db.SaveChangesAsync();
        Assert.Contains("marked unavailable", (await rig.SuggestAsync(id)).Note);
    }

    [Fact]
    public async Task The_person_who_already_holds_the_request_is_listed_but_is_never_the_pick()
    {
        var rig = await CreateAsync();
        await LinkAsync(rig, Sam, Neha);
        await GiveOpenWorkAsync(rig, Neha, 4);
        var id = await rig.Host.RaiseHardwareAsync(Sam);

        var answer = await rig.SuggestAsync(id);

        Assert.Equal(Neha, answer.RecommendedAssigneeId);
        var sam = answer.Candidates.Single(item => item.AssigneeId == Sam);
        Assert.True(sam.IsCurrent);
        Assert.False(sam.IsRecommended);
        Assert.Equal(1, sam.Rank);
    }

    [Fact]
    public async Task If_the_only_person_who_can_take_it_already_holds_it_there_is_no_pick()
    {
        var rig = await CreateAsync();
        await LinkAsync(rig, Sam);
        var id = await rig.Host.RaiseHardwareAsync(Sam);

        var answer = await rig.SuggestAsync(id);

        Assert.Null(answer.RecommendedAssigneeId);
        Assert.NotNull(answer.Note);
    }

    [Fact]
    public async Task The_model_is_told_numbers_and_labels_and_never_a_name()
    {
        var rig = await CreateAsync(fromModel: true);
        await LinkAsync(rig, Sam, Neha);
        await GiveOpenWorkAsync(rig, Sam, 2);
        var id = await OpenRequestAsync(rig);

        await rig.SuggestAsync(id);

        var request = Assert.Single(rig.Received);
        Assert.Equal("Hardware", request.SubCategory);
        Assert.Equal(AssigneeSuggestionService.WindowDays, request.Days);
        Assert.Equal(["Candidate A", "Candidate B"], request.Candidates.Select(item => item.Label));
        Assert.Equal([true, false], request.Candidates.Select(item => item.IsRecommended));
        Assert.Equal([0, 2], request.Candidates.Select(item => item.OpenRequests));
        Assert.DoesNotContain("Neha", request.ToString());
        Assert.DoesNotContain("Sam", request.ToString());
    }

    [Fact]
    public async Task At_most_three_candidates_are_described_and_the_current_assignee_is_not_one_of_them()
    {
        var rig = await CreateAsync(fromModel: true);
        await LinkAsync(rig, Sam, Neha);
        var id = await rig.Host.RaiseHardwareAsync(Sam);

        var answer = await rig.SuggestAsync(id);

        Assert.Single(rig.Received.Single().Candidates);
        Assert.Null(answer.Candidates.Single(item => item.AssigneeId == Sam).Reason);
        Assert.NotNull(answer.Candidates.Single(item => item.AssigneeId == Neha).Reason);
    }

    [Fact]
    public async Task A_model_that_worded_the_reasons_is_labelled_as_an_AI_suggestion()
    {
        var rig = await CreateAsync(fromModel: true);
        await LinkAsync(rig, Sam);
        var id = await OpenRequestAsync(rig);

        var answer = await rig.SuggestAsync(id);

        Assert.Equal("ai", answer.Source);
        Assert.Equal(AssigneeSuggestionService.AiLabel, answer.Label);
        Assert.Equal("A good fit: 0 open.", answer.Candidates.Single(item => item.AssigneeId == Sam).Reason);
    }

    [Fact]
    public async Task When_the_fallback_worded_it_the_suggestion_says_it_is_basic_and_still_has_reasons()
    {
        var rig = await CreateAsync();
        await LinkAsync(rig, Sam);
        var id = await OpenRequestAsync(rig);

        var answer = await rig.SuggestAsync(id);

        Assert.Equal("basic", answer.Source);
        Assert.Equal(AssigneeSuggestionService.BasicLabel, answer.Label);
        Assert.Equal("No open requests.", answer.Candidates.Single(item => item.AssigneeId == Sam).Reason);
    }

    [Fact]
    public async Task The_rule_based_provider_chosen_on_purpose_is_also_basic()
    {
        var rig = await CreateAsync();
        await LinkAsync(rig, Sam);
        rig.Ai.Setup(item => item.ExplainAssigneeChoiceAsync(It.IsAny<AssigneeExplainRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AiResult<IReadOnlyList<string>>(["Fine."], false, RuleBasedAiProvider.Name));
        var id = await OpenRequestAsync(rig);

        var answer = await rig.SuggestAsync(id);

        Assert.Equal("basic", answer.Source);
    }

    [Fact]
    public async Task Showing_a_pick_is_counted_with_the_provider_and_no_text_and_the_id_comes_back()
    {
        var rig = await CreateAsync(fromModel: true);
        await LinkAsync(rig, Sam);
        var id = await OpenRequestAsync(rig);

        var answer = await rig.SuggestAsync(id);

        var row = await rig.Host.Db.AiInteractions.SingleAsync();
        Assert.Equal(answer.InteractionId, row.Id);
        Assert.Equal(AiInteractionKind.AssigneeSuggestion, row.Kind);
        Assert.Equal(Asha, row.UserId);
        Assert.Equal(id, row.RequestId);
        Assert.Equal("Gemini", row.Provider);
        Assert.False(row.IsFallback);
        Assert.Equal(AiInteractionOutcome.Shown, row.Outcome);
    }
}
