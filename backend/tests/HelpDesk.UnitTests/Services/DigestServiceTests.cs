using FluentValidation.TestHelper;
using HelpDesk.Api.Common.Errors;
using HelpDesk.Api.Domain.Constants;
using HelpDesk.Api.Domain.Entities;
using HelpDesk.Api.Domain.Enums;
using HelpDesk.Api.Dtos;
using HelpDesk.Api.Infrastructure.Ai;
using HelpDesk.Api.Services;
using HelpDesk.Api.Validators;
using Microsoft.EntityFrameworkCore;
using Moq;
using Xunit;
using static HelpDesk.UnitTests.Services.WorkflowTestHost;

namespace HelpDesk.UnitTests.Services;

public class DigestServiceTests
{
    private sealed class Rig(WorkflowTestHost host, Mock<IAiService> ai, Mock<IAiFeatures> features, DigestService sut)
    {
        public WorkflowTestHost Host { get; } = host;

        public Mock<IAiService> Ai { get; } = ai;

        public Mock<IAiFeatures> Features { get; } = features;

        public List<DigestRequest> Asked { get; } = [];

        public bool FromModel { get; set; } = true;

        public DigestAnswer Answer { get; set; } = new("A steady period.", ["Resolution got faster."], [], []);

        public Task<DigestDto> GetAsync(int days = 7, int actor = Asha) => sut.GetAsync(actor, days, CancellationToken.None);
    }

    private static async Task<Rig> CreateAsync(bool featureOn = true)
    {
        var host = await WorkflowTestHost.CreateAsync();
        var ai = new Mock<IAiService>();
        var features = new Mock<IAiFeatures>();
        features.SetupGet(item => item.DigestEnabled).Returns(featureOn);
        var sut = new DigestService(host.Db, ai.Object, features.Object, new AiInteractionLog(host.Db, host.Clock), host.Settings, host.Clock);
        var rig = new Rig(host, ai, features, sut);
        ai.Setup(item => item.DigestAsync(It.IsAny<DigestRequest>(), It.IsAny<CancellationToken>()))
            .Callback((DigestRequest request, CancellationToken _) => rig.Asked.Add(request))
            .ReturnsAsync(() => rig.FromModel
                ? new AiResult<DigestAnswer>(rig.Answer, false, "Gemini")
                : new AiResult<DigestAnswer>(rig.Answer, true, RuleBasedAiProvider.Name));
        return rig;
    }

    /// <summary>A Hardware request that Sam starts and resolves after the given hours, and that Ravi rates.</summary>
    private static async Task<int> ResolvedAsync(Rig rig, int? score = null, string? comment = null, double hours = 2)
    {
        var id = await rig.Host.RaiseHardwareAsync();
        await rig.Host.StartAsync(id);
        rig.Host.Clock.Advance(TimeSpan.FromHours(hours));
        await rig.Host.ResolveAsync(id);
        if (score is { } value)
        {
            await rig.Host.Ratings.RateAsync(Ravi, Roles.Requester, id, new RateRequestDto(value, comment), CancellationToken.None);
        }

        return id;
    }

    [Fact]
    public async Task An_empty_period_is_written_by_the_template_without_asking_a_model()
    {
        var rig = await CreateAsync();

        var digest = await rig.GetAsync();

        Assert.Empty(rig.Asked);
        Assert.Equal("basic", digest.Source);
        Assert.Equal("Basic digest", digest.Label);
        Assert.Equal("Nothing was raised, resolved or rated in the last 7 days.", digest.Headline);
        Assert.Equal(7, digest.Days);
        Assert.Equal(rig.Host.Clock.GetUtcNow(), digest.GeneratedAt);
    }

    [Fact]
    public async Task The_numbers_come_from_the_requests_of_the_period_and_the_one_before()
    {
        var rig = await CreateAsync();
        await rig.Host.RaiseHardwareAsync();
        rig.Host.Clock.Advance(TimeSpan.FromDays(10));
        await ResolvedAsync(rig, hours: 3);
        await rig.Host.RaiseHardwareAsync();
        await rig.Host.RaiseOutageAsync();

        await rig.GetAsync();

        var facts = rig.Asked.Single().Facts;
        Assert.Equal((7, 3, 1, 1), (facts.Days, facts.Created, facts.PreviousCreated, facts.Resolved));
        Assert.Equal(3, facts.OpenNow);
        Assert.Equal(1, facts.OpenOutages);
        Assert.Equal(180, facts.AverageResolveMinutes);
        Assert.Null(facts.PreviousAverageResolveMinutes);
        Assert.Equal([("Hardware", 2, 1), ("Server / Network Outage", 1, 0)], facts.TopSubCategories.Select(item => (item.Name, item.Created, item.PreviousCreated)));
    }

    [Fact]
    public async Task Answered_holds_and_asks_to_hand_over_are_counted_as_they_are_now()
    {
        var rig = await CreateAsync();
        var held = await rig.Host.RaiseHardwareAsync();
        await rig.Host.StartAsync(held);
        await rig.Host.Workflow.ChangeStatusAsync(Sam, Roles.Assignee, held, new ChangeStatusDto(RequestStatus.BlockedWaitingForApproval, HoldReason.Information, "Which update was it?", null), CancellationToken.None);
        await rig.GetAsync();
        rig.Host.Clock.Advance(TimeSpan.FromMinutes(5));
        await rig.Host.Comments.AddAsync(Ravi, Roles.Requester, held, new AddCommentDto("The one from Monday.", false), CancellationToken.None);
        await rig.Host.ReassignAsks.AskAsync(Sam, Roles.Assignee, held, new ReassignAskDto("Not my area.", null), CancellationToken.None);
        await rig.GetAsync();

        Assert.Equal((0, 0), (rig.Asked[0].Facts.RequesterReplied, rig.Asked[0].Facts.ReassignAsked));
        Assert.Equal((1, 1), (rig.Asked[1].Facts.RequesterReplied, rig.Asked[1].Facts.ReassignAsked));
    }

    [Fact]
    public async Task The_thirty_day_digest_reaches_further_back_than_the_seven_day_one()
    {
        var rig = await CreateAsync();
        await ResolvedAsync(rig);
        rig.Host.Clock.Advance(TimeSpan.FromDays(10));
        await rig.Host.RaiseHardwareAsync();

        await rig.GetAsync(7);
        await rig.GetAsync(30);

        Assert.Equal((1, 1), (rig.Asked[0].Facts.Created, rig.Asked[0].Facts.PreviousCreated));
        Assert.Equal((2, 0), (rig.Asked[1].Facts.Created, rig.Asked[1].Facts.PreviousCreated));
        Assert.Equal(0, rig.Asked[0].Facts.Resolved);
        Assert.Equal(1, rig.Asked[1].Facts.Resolved);
    }

    [Fact]
    public async Task Resolved_within_the_deadline_is_a_share_of_the_resolved_and_is_set_against_the_period_before()
    {
        var rig = await CreateAsync();
        await ResolvedAsync(rig, hours: 2);
        await ResolvedAsync(rig, hours: 30);
        rig.Host.Clock.Advance(TimeSpan.FromDays(8));
        await ResolvedAsync(rig, hours: 2);

        await rig.GetAsync();

        var facts = rig.Asked.Single().Facts;
        Assert.Equal((1, 2), (facts.Resolved, facts.PreviousResolved));
        Assert.Equal(100, facts.SlaMetPercent);
        Assert.Equal(50, facts.PreviousSlaMetPercent);
    }

    [Fact]
    public async Task Nothing_resolved_means_no_share()
    {
        var rig = await CreateAsync();
        await rig.Host.RaiseHardwareAsync();

        await rig.GetAsync();

        var facts = rig.Asked.Single().Facts;
        Assert.Null(facts.SlaMetPercent);
        Assert.Null(facts.PreviousSlaMetPercent);
    }

    [Fact]
    public async Task The_busiest_day_is_the_day_with_most_requests_raised_and_the_earlier_one_wins_a_tie()
    {
        var rig = await CreateAsync();
        await rig.Host.RaiseHardwareAsync();
        await rig.Host.RaiseOutageAsync();
        rig.Host.Clock.Advance(TimeSpan.FromDays(1));
        await rig.Host.RaiseHardwareAsync();
        await rig.Host.RaiseHardwareAsync();
        rig.Host.Clock.Advance(TimeSpan.FromDays(1));
        await rig.Host.RaiseHardwareAsync();

        await rig.GetAsync();

        var facts = rig.Asked.Single().Facts;
        Assert.Equal(new DigestBusiestDay(new DateOnly(2026, 12, 1), 2), facts.BusiestDay);
        Assert.Equal(1, facts.OutagesRaised);
    }

    [Fact]
    public async Task A_request_reopened_in_the_period_is_counted_once_however_often()
    {
        var rig = await CreateAsync();
        var id = await ResolvedAsync(rig);
        var older = await ResolvedAsync(rig);
        rig.Host.Db.RequestHistories.AddRange(
            new RequestHistory { RequestId = id, EventType = HistoryEventType.Reopened, CreatedAt = rig.Host.Clock.GetUtcNow() },
            new RequestHistory { RequestId = id, EventType = HistoryEventType.Reopened, CreatedAt = rig.Host.Clock.GetUtcNow() },
            new RequestHistory { RequestId = older, EventType = HistoryEventType.Reopened, CreatedAt = rig.Host.Clock.GetUtcNow().AddDays(-20) });
        await rig.Host.Db.SaveChangesAsync();

        await rig.GetAsync();

        Assert.Equal(1, rig.Asked.Single().Facts.Reopened);
    }

    [Fact]
    public async Task The_queue_figures_describe_the_open_requests_now()
    {
        var rig = await CreateAsync();
        await rig.Host.RaiseHardwareAsync(assigneeId: null);
        await rig.Host.RaiseOutageAsync();
        await rig.Host.RaiseHardwareAsync();
        await ResolvedAsync(rig);
        var vpn = await rig.Host.Db.Requests.FirstAsync();
        vpn.VpnExpiryDate = new DateOnly(2026, 12, 5);
        await rig.Host.Db.SaveChangesAsync();

        await rig.GetAsync();

        var facts = rig.Asked.Single().Facts;
        Assert.Equal(1, facts.Unassigned);
        Assert.Equal(1, facts.OpenOutages);
        Assert.Equal(0, facts.OutagesOverdue);
        Assert.Equal(1, facts.CriticalOrHigh);
        Assert.Equal(0, facts.OnHold);
        Assert.Equal(1, facts.VpnEndingSoon);
        Assert.Equal(14, facts.VpnWindowDays);
    }

    [Fact]
    public async Task An_open_outage_past_its_deadline_is_told_apart()
    {
        var rig = await CreateAsync();
        await rig.Host.RaiseOutageAsync();
        rig.Host.Clock.Advance(TimeSpan.FromHours(30));

        await rig.GetAsync();

        var facts = rig.Asked.Single().Facts;
        Assert.Equal((1, 1), (facts.OpenOutages, facts.OutagesOverdue));
    }

    [Fact]
    public async Task The_average_rating_is_set_against_the_period_before()
    {
        var rig = await CreateAsync();
        await ResolvedAsync(rig, 3);
        rig.Host.Clock.Advance(TimeSpan.FromDays(8));
        await ResolvedAsync(rig, 5);
        await ResolvedAsync(rig, 4);

        await rig.GetAsync();

        var facts = rig.Asked.Single().Facts;
        Assert.Equal((4.5, 2, 3.0), (facts.AverageRating, facts.RatingCount, facts.PreviousAverageRating));
    }

    [Fact]
    public async Task Ratings_are_counted_and_the_low_ones_are_told_apart()
    {
        var rig = await CreateAsync();
        await ResolvedAsync(rig, 5);
        await ResolvedAsync(rig, 4);
        await ResolvedAsync(rig, 2);
        await ResolvedAsync(rig, 1);

        await rig.GetAsync();

        var facts = rig.Asked.Single().Facts;
        Assert.Equal((3.0, 4, 2), (facts.AverageRating, facts.RatingCount, facts.LowRatings));
    }

    [Fact]
    public async Task Comments_are_given_only_from_three_on_and_only_redacted()
    {
        var rig = await CreateAsync();
        await ResolvedAsync(rig, 5, "Sam Assignee was quick, mail me at ravi@example.com");
        await ResolvedAsync(rig, 3, "Waited far too long for the first answer.");

        await rig.GetAsync();
        Assert.Empty(rig.Asked.Last().Comments);

        await ResolvedAsync(rig, 4, "Fixed, but call +44 7700 900123 would have been better.");
        await rig.GetAsync();

        var given = rig.Asked.Last().Comments;
        Assert.Equal(3, given.Count);
        Assert.Contains("[NAME_1] was quick, mail me at [EMAIL_1]", given);
        Assert.Contains(given, comment => comment.Contains("[PHONE_1]"));
        Assert.DoesNotContain(given, comment => comment.Contains("Sam Assignee") || comment.Contains("example.com") || comment.Contains("7700"));
    }

    [Fact]
    public async Task A_rating_without_a_comment_gives_no_comment_and_a_comment_older_than_the_period_is_left_out()
    {
        var rig = await CreateAsync();
        await ResolvedAsync(rig, 5, "Old comment one.");
        await ResolvedAsync(rig, 5, "Old comment two.");
        await ResolvedAsync(rig, 5, "Old comment three.");
        rig.Host.Clock.Advance(TimeSpan.FromDays(10));
        await ResolvedAsync(rig, 5);
        await ResolvedAsync(rig, 4, "  ");

        await rig.GetAsync(7);

        Assert.Empty(rig.Asked.Single().Comments);
        Assert.Equal(2, rig.Asked.Single().Facts.RatingCount);
    }

    [Fact]
    public async Task The_model_is_given_the_directory_names_only_to_check_the_answer_and_never_a_person_in_the_numbers()
    {
        var rig = await CreateAsync();
        await ResolvedAsync(rig, 5);

        var digest = await rig.GetAsync();

        Assert.Contains("Sam Assignee", rig.Asked.Single().People);
        var shown = string.Join(' ', digest.Numbers.Select(row => $"{row.Label} {row.Value}"));
        Assert.DoesNotContain("Sam", shown);
        Assert.DoesNotContain("Ravi", shown);
        Assert.DoesNotContain("Asha", shown);
    }

    [Fact]
    public async Task What_the_model_wrote_is_returned_with_the_numbers_it_was_made_from_and_is_logged_as_shown()
    {
        var rig = await CreateAsync();
        await ResolvedAsync(rig, 5);

        var digest = await rig.GetAsync(7, Asha);

        Assert.Equal("ai", digest.Source);
        Assert.Equal("AI digest", digest.Label);
        Assert.Equal("A steady period.", digest.Headline);
        Assert.Equal(["Resolution got faster."], digest.Highlights);
        Assert.Contains(new DigestNumberDto("Resolved in the period", "1, against 0 in the period before"), digest.Numbers);
        var logged = await rig.Host.Db.AiInteractions.SingleAsync(item => item.Kind == AiInteractionKind.Digest);
        Assert.Equal((digest.InteractionId, Asha, "Gemini", false, AiInteractionOutcome.Shown), (logged.Id, logged.UserId, logged.Provider, logged.IsFallback, logged.Outcome));
        Assert.Null(logged.RequestId);
    }

    [Fact]
    public async Task A_fallback_answer_is_labelled_basic_and_logged_as_a_fallback()
    {
        var rig = await CreateAsync();
        rig.FromModel = false;
        await ResolvedAsync(rig, 5);

        var digest = await rig.GetAsync();

        Assert.Equal(("basic", "Basic digest"), (digest.Source, digest.Label));
        var logged = await rig.Host.Db.AiInteractions.SingleAsync();
        Assert.True(logged.IsFallback);
        Assert.Equal(RuleBasedAiProvider.Name, logged.Provider);
    }

    [Fact]
    public async Task An_empty_period_is_logged_too()
    {
        var rig = await CreateAsync();

        await rig.GetAsync();

        var logged = await rig.Host.Db.AiInteractions.SingleAsync();
        Assert.Equal((AiInteractionKind.Digest, true, RuleBasedAiProvider.Name), (logged.Kind, logged.IsFallback, logged.Provider));
    }

    [Fact]
    public async Task When_the_digest_is_switched_off_it_is_not_found_and_nothing_is_asked_or_logged()
    {
        var rig = await CreateAsync(featureOn: false);

        await Assert.ThrowsAsync<NotFoundException>(() => rig.GetAsync());

        Assert.Empty(rig.Asked);
        Assert.Empty(rig.Host.Db.AiInteractions);
    }

    public class The_query
    {
        private static readonly DigestQueryValidator Validator = new();

        [Theory]
        [InlineData(7)]
        [InlineData(30)]
        public void Seven_and_thirty_days_are_accepted(int days) =>
            Validator.TestValidate(new DigestQuery { Days = days }).ShouldNotHaveAnyValidationErrors();

        [Theory]
        [InlineData(0)]
        [InlineData(-7)]
        [InlineData(14)]
        [InlineData(365)]
        public void Any_other_length_is_refused(int days) =>
            Validator.TestValidate(new DigestQuery { Days = days }).ShouldHaveValidationErrorFor(query => query.Days);

        [Fact]
        public void No_length_means_seven_days() => Assert.Equal(7, new DigestQuery().Days);
    }
}
