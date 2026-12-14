using HelpDesk.Api.Common.Errors;
using HelpDesk.Api.Domain.Constants;
using HelpDesk.Api.Domain.Enums;
using HelpDesk.Api.Dtos;
using HelpDesk.Api.Validators;
using Microsoft.EntityFrameworkCore;
using Xunit;
using static HelpDesk.UnitTests.Services.WorkflowTestHost;

namespace HelpDesk.UnitTests.Services;

/// <summary>The satisfaction rating: who may give it, when, what it changes, and who hears about it.</summary>
public class RatingServiceTests
{
    private static Task<RequestDetailDto> Rate(WorkflowTestHost host, int id, int score, string? comment = null, int user = Ravi, string role = Roles.Requester) =>
        host.Ratings.RateAsync(user, role, id, new RateRequestDto(score, comment), default);

    private static async Task<int> ResolvedAsync(WorkflowTestHost host)
    {
        var id = await host.RaiseHardwareAsync();
        await host.StartAsync(id);
        await host.ResolveAsync(id);
        return id;
    }

    [Fact]
    public async Task The_Requester_rates_a_resolved_request_and_every_viewer_who_may_sees_it()
    {
        var host = await WorkflowTestHost.CreateAsync();
        var id = await ResolvedAsync(host);

        var detail = await Rate(host, id, 4, "  Quick and polite.  ");

        Assert.Equal(4, detail.Rating!.Score);
        Assert.Equal("Quick and polite.", detail.Rating.Comment);
        Assert.Equal(host.Clock.GetUtcNow(), detail.Rating.RatedAt);
        Assert.Equal(4, (await host.Requests.GetByIdAsync(Sam, Roles.Assignee, id, default)).Rating!.Score);
        Assert.Equal(4, (await host.Requests.GetByIdAsync(Asha, Roles.Admin, id, default)).Rating!.Score);
    }

    [Fact]
    public async Task The_rating_is_offered_to_the_Requester_only_once_support_resolved_the_request()
    {
        var host = await WorkflowTestHost.CreateAsync();
        var id = await host.RaiseHardwareAsync();
        await host.StartAsync(id);

        Assert.DoesNotContain(RequestAction.Rate, (await host.Requests.GetByIdAsync(Ravi, Roles.Requester, id, default)).Actions);

        await host.ResolveAsync(id);

        Assert.Contains(RequestAction.Rate, (await host.Requests.GetByIdAsync(Ravi, Roles.Requester, id, default)).Actions);
        Assert.DoesNotContain(RequestAction.Rate, (await host.Requests.GetByIdAsync(Sam, Roles.Assignee, id, default)).Actions);
        Assert.DoesNotContain(RequestAction.Rate, (await host.Requests.GetByIdAsync(Asha, Roles.Admin, id, default)).Actions);
    }

    [Fact]
    public async Task A_request_that_is_not_resolved_cannot_be_rated()
    {
        var host = await WorkflowTestHost.CreateAsync();
        var id = await host.RaiseHardwareAsync();
        await host.StartAsync(id);

        await Assert.ThrowsAsync<ConflictException>(() => Rate(host, id, 5));
        Assert.Empty(await host.Db.RequestRatings.ToListAsync());
    }

    [Fact]
    public async Task A_request_closed_because_its_approval_was_rejected_cannot_be_rated()
    {
        var host = await WorkflowTestHost.CreateAsync();
        var vpn = await host.RaiseVpnAsync();
        await host.Approvals.RejectAsync(Meera, Roles.Requester, vpn.Id, new RejectRequestDto("Not needed.", null), default);

        await Assert.ThrowsAsync<ConflictException>(() => Rate(host, vpn.Id, 1));
        Assert.DoesNotContain(RequestAction.Rate, (await host.Requests.GetByIdAsync(Ravi, Roles.Requester, vpn.Id, default)).Actions);
    }

    [Fact]
    public async Task Only_the_person_who_raised_the_request_may_rate_it()
    {
        var host = await WorkflowTestHost.CreateAsync();
        var id = await ResolvedAsync(host);

        await Assert.ThrowsAsync<ForbiddenException>(() => Rate(host, id, 5, null, Sam, Roles.Assignee));
        await Assert.ThrowsAsync<ForbiddenException>(() => Rate(host, id, 5, null, Asha, Roles.Admin));
        await Assert.ThrowsAsync<NotFoundException>(() => Rate(host, id, 5, null, Priya, Roles.Requester));
        await Assert.ThrowsAsync<NotFoundException>(() => Rate(host, 9999, 5));
        Assert.Empty(await host.Db.RequestRatings.ToListAsync());
    }

    [Fact]
    public async Task A_manager_who_may_read_the_request_cannot_rate_it_or_see_the_rating()
    {
        var host = await WorkflowTestHost.CreateAsync();
        var vpn = await host.RaiseVpnAsync();
        await host.Approvals.ApproveAsync(Meera, Roles.Requester, vpn.Id, new ApproveRequestDto(null, null), default);
        var approved = await host.Requests.GetByIdAsync(Asha, Roles.Admin, vpn.Id, default);
        if (approved.AssigneeName is null)
        {
            await host.Workflow.AssignAsync(Asha, Roles.Admin, vpn.Id, new AssignRequestDto(Sam, approved.RowVersion), default);
        }

        await host.ResolveAsync(vpn.Id);
        await Rate(host, vpn.Id, 5);

        var seenByApprover = await host.Requests.GetByIdAsync(Meera, Roles.Requester, vpn.Id, default);

        Assert.Null(seenByApprover.Rating);
        await Assert.ThrowsAsync<ForbiddenException>(() => Rate(host, vpn.Id, 1, null, Meera, Roles.Requester));
    }

    [Fact]
    public async Task Rating_again_replaces_the_rating_and_the_history_keeps_both()
    {
        var host = await WorkflowTestHost.CreateAsync();
        var id = await ResolvedAsync(host);
        await Rate(host, id, 2, "Slow.");
        host.Clock.Advance(TimeSpan.FromMinutes(5));

        var detail = await Rate(host, id, 5, "Fixed it properly after all.");

        Assert.Equal(5, detail.Rating!.Score);
        Assert.Single(await host.Db.RequestRatings.ToListAsync());
        var events = await host.Db.RequestHistories.Where(item => item.RequestId == id && item.EventType == HistoryEventType.Rated).OrderBy(item => item.Id).ToListAsync();
        Assert.Equal([(null, "2", "Slow."), ("2", "5", "Fixed it properly after all.")], events.Select(item => (item.OldValue, item.NewValue, item.Reason)));
        Assert.All(events, item => Assert.Equal(Ravi, item.ActorUserId));
    }

    [Fact]
    public async Task A_blank_comment_is_saved_as_no_comment()
    {
        var host = await WorkflowTestHost.CreateAsync();
        var id = await ResolvedAsync(host);

        var detail = await Rate(host, id, 3, "   ");

        Assert.Null(detail.Rating!.Comment);
    }

    [Fact]
    public async Task Reopening_removes_the_rating_so_the_next_resolution_is_rated_afresh_and_the_history_still_has_it()
    {
        var host = await WorkflowTestHost.CreateAsync();
        var id = await ResolvedAsync(host);
        await Rate(host, id, 1, "Not fixed.");
        var current = await host.Requests.GetByIdAsync(Ravi, Roles.Requester, id, default);

        var reopened = await host.Workflow.ReopenAsync(Ravi, Roles.Requester, id, new ReopenRequestDto("Still broken.", current.RowVersion), default);

        Assert.Null(reopened.Rating);
        Assert.Empty(await host.Db.RequestRatings.ToListAsync());
        Assert.Single(await host.Db.RequestHistories.Where(item => item.EventType == HistoryEventType.Rated).ToListAsync());
        Assert.DoesNotContain(RequestAction.Rate, reopened.Actions);

        await host.ResolveAsync(id);
        Assert.Equal(5, (await Rate(host, id, 5)).Rating!.Score);
    }

    [Fact]
    public async Task The_Assignee_is_told_in_the_bell_with_the_comment_and_the_Requester_is_not()
    {
        var host = await WorkflowTestHost.CreateAsync();
        var id = await ResolvedAsync(host);
        host.Db.Notifications.RemoveRange(host.Db.Notifications);
        await host.Db.SaveChangesAsync();

        await Rate(host, id, 5, "Great work.");

        var line = Assert.Single(await host.Db.Notifications.Where(item => item.UserId == Sam).ToListAsync());
        Assert.Equal("Rated", line.Type);
        Assert.Equal("Ravi Requester rated the resolution 5 of 5", line.Title);
        Assert.Equal("Great work.", line.Body);
        Assert.Equal(id, line.RequestId);
        Assert.Empty(await host.Db.Notifications.Where(item => item.UserId == Ravi).ToListAsync());
        Assert.DoesNotContain(host.Outbox.Sent, email => email.Event == "Rated");
    }

    [Fact]
    public async Task A_rating_without_a_comment_shows_the_stars_in_the_bell()
    {
        var host = await WorkflowTestHost.CreateAsync();
        var id = await ResolvedAsync(host);

        await Rate(host, id, 3);

        var line = await host.Db.Notifications.Where(item => item.UserId == Sam && item.Type == "Rated").SingleAsync();
        Assert.Equal("★★★☆☆", line.Body);
    }

    [Fact]
    public async Task The_dashboard_averages_the_ratings_of_the_last_thirty_days()
    {
        var host = await WorkflowTestHost.CreateAsync();
        Assert.Equal(new SatisfactionDto(null, 0, 30), (await host.Reports.GetDashboardAsync(default)).Satisfaction);

        var first = await ResolvedAsync(host);
        var second = await ResolvedAsync(host);
        var old = await ResolvedAsync(host);
        await Rate(host, old, 1);
        host.Clock.Advance(TimeSpan.FromDays(31));
        await Rate(host, first, 5);
        await Rate(host, second, 4);

        Assert.Equal(new SatisfactionDto(4.5, 2, 30), (await host.Reports.GetDashboardAsync(default)).Satisfaction);
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, true)]
    [InlineData(5, true)]
    [InlineData(6, false)]
    [InlineData(-1, false)]
    public void The_score_must_be_from_1_to_5(int score, bool valid) =>
        Assert.Equal(valid, new RateRequestDtoValidator().Validate(new RateRequestDto(score, null)).IsValid);

    [Fact]
    public void The_comment_is_at_most_500_characters()
    {
        var validator = new RateRequestDtoValidator();

        Assert.True(validator.Validate(new RateRequestDto(3, new string('a', 500))).IsValid);
        Assert.False(validator.Validate(new RateRequestDto(3, new string('a', 501))).IsValid);
    }
}
