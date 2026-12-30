using FluentValidation.TestHelper;
using HelpDesk.Api.Domain.Constants;
using HelpDesk.Api.Domain.Entities;
using HelpDesk.Api.Domain.Enums;
using HelpDesk.Api.Dtos;
using HelpDesk.Api.Services;
using HelpDesk.Api.Validators;
using Microsoft.EntityFrameworkCore;
using Xunit;
using static HelpDesk.UnitTests.Services.WorkflowTestHost;

namespace HelpDesk.UnitTests.Services;

public class ReportServiceTests
{
    // The host clock starts on Tuesday 1 December 2026 at 09:00 UTC.
    private static async Task<DashboardDto> DashboardAsync(WorkflowTestHost host) => await host.Reports.GetDashboardAsync(default);

    [Fact]
    public async Task An_empty_help_desk_shows_zeros_and_every_assignee()
    {
        var host = await CreateAsync();

        var dashboard = await DashboardAsync(host);

        Assert.Equal(new AllRequestsSummaryDto(0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0), dashboard.Counts);
        Assert.Equal(4, dashboard.ByStatus.Count);
        Assert.All(dashboard.ByStatus, item => Assert.Equal(0, item.Count));
        Assert.Equal([Priority.Low, Priority.Medium, Priority.High, Priority.Critical], dashboard.OpenByPriority.Select(item => item.Priority));
        Assert.Empty(dashboard.OpenOutages);
        Assert.Empty(dashboard.ExpiringVpn);
        Assert.Null(dashboard.AverageResolveMinutes);
        Assert.Equal(["Neha Assignee", "Sam Assignee"], dashboard.Workload.Select(item => item.FullName));
        Assert.All(dashboard.Workload, item => Assert.Equal((0, 0), (item.Open, item.Overdue)));
    }

    [Fact]
    public async Task Counts_split_the_queue_by_status_priority_and_assignment()
    {
        var host = await CreateAsync();
        var started = await host.RaiseHardwareAsync(Sam);
        await host.StartAsync(started);
        await host.RaiseHardwareAsync(assigneeId: null);
        await host.RaiseOutageAsync(Neha);
        var done = await host.RaiseHardwareAsync(Sam);
        await host.StartAsync(done);
        await host.ResolveAsync(done);
        await host.RaiseVpnAsync();

        var dashboard = await DashboardAsync(host);

        Assert.Equal(5, dashboard.Counts.All);
        Assert.Equal(4, dashboard.Counts.Open);
        Assert.Equal(1, dashboard.Counts.Resolved);
        Assert.Equal(2, dashboard.Counts.Unassigned); // the plain request and the VPN request waiting for its approver
        Assert.Equal(1, dashboard.Counts.WaitingForApproval);
        Assert.Equal(1, dashboard.ByStatus.Single(item => item.Status == RequestStatus.InProgress).Count);
        Assert.Equal(1, dashboard.ByStatus.Single(item => item.Status == RequestStatus.Resolved).Count);
        Assert.Equal(1, dashboard.OpenByPriority.Single(item => item.Priority == Priority.High).Count);
        Assert.Equal(3, dashboard.OpenByPriority.Single(item => item.Priority == Priority.Medium).Count);
    }

    [Fact]
    public async Task A_request_near_its_target_is_at_risk_and_one_past_it_is_overdue()
    {
        var host = await CreateAsync();
        var risky = await host.RaiseHardwareAsync(Sam);
        await host.StartAsync(risky);
        var late = await host.RaiseHardwareAsync(Neha);
        await host.StartAsync(late, Neha);

        host.Clock.Advance(TimeSpan.FromHours(20)); // 80% of 24 hours is 19.2 hours
        var atRisk = await DashboardAsync(host);
        Assert.Equal((2, 0), (atRisk.Counts.AtRisk, atRisk.Counts.Overdue));

        host.Clock.Advance(TimeSpan.FromHours(5));
        var overdue = await DashboardAsync(host);
        Assert.Equal((0, 2), (overdue.Counts.AtRisk, overdue.Counts.Overdue));
        Assert.Equal(new WorkloadDto(Sam, "Sam Assignee", true, 1, 1), overdue.Workload.Single(item => item.AssigneeId == Sam));
    }

    [Fact]
    public async Task A_request_on_hold_is_neither_at_risk_nor_overdue_because_its_clock_is_stopped()
    {
        var host = await CreateAsync();
        var id = await host.RaiseHardwareAsync(Sam);
        await host.StartAsync(id);
        await host.Workflow.ChangeStatusAsync(Sam, Roles.Assignee, id, new ChangeStatusDto(RequestStatus.BlockedWaitingForApproval, HoldReason.Information, "Which model?", null), default);

        host.Clock.Advance(TimeSpan.FromDays(10));

        var counts = (await DashboardAsync(host)).Counts;
        Assert.Equal((0, 0), (counts.AtRisk, counts.Overdue));
    }

    [Fact]
    public async Task A_reopened_request_is_counted_once_it_has_been_reopened()
    {
        var host = await CreateAsync();
        var id = await host.RaiseHardwareAsync(Sam);
        await host.StartAsync(id);
        await host.ResolveAsync(id);
        await host.Workflow.ReopenAsync(Ravi, Roles.Requester, id, new ReopenRequestDto("Still broken.", null), default);

        var counts = (await DashboardAsync(host)).Counts;

        Assert.Equal((1, 0, 1), (counts.Reopened, counts.Resolved, counts.Open));
    }

    [Fact]
    public async Task An_approval_that_waited_past_two_working_days_is_counted_and_listed()
    {
        var host = await CreateAsync();
        var vpn = await host.RaiseVpnAsync();

        host.Clock.Advance(TimeSpan.FromDays(1));
        Assert.Equal(0, (await DashboardAsync(host)).Counts.ApprovalWaitingTooLong);

        host.Clock.Advance(TimeSpan.FromDays(2)); // Thursday 09:00
        var counts = (await DashboardAsync(host)).Counts;
        var list = await host.Requests.GetAllAsync(new AllRequestsQuery { View = AdminQuickView.ApprovalWaitingTooLong }, default);

        Assert.Equal(1, counts.ApprovalWaitingTooLong);
        Assert.Equal([vpn.Id], list.Items.Select(item => item.Id));
    }

    [Fact]
    public async Task Every_dashboard_count_equals_the_rows_of_the_list_it_links_to()
    {
        var host = await CreateAsync();
        var a = await host.RaiseHardwareAsync(Sam);
        await host.StartAsync(a);
        var b = await host.RaiseHardwareAsync(Neha);
        await host.StartAsync(b, Neha);
        await host.RaiseHardwareAsync(assigneeId: null);
        var c = await host.RaiseHardwareAsync(Sam);
        await host.StartAsync(c);
        await host.ResolveAsync(c);
        await host.Workflow.ReopenAsync(Ravi, Roles.Requester, c, new ReopenRequestDto("Again.", null), default);
        await host.RaiseVpnAsync();
        host.Clock.Advance(TimeSpan.FromHours(21));
        host.Clock.Advance(TimeSpan.FromDays(3));

        var counts = (await DashboardAsync(host)).Counts;

        async Task<int> Rows(AdminQuickView view, RequestStatus? status = null) =>
            (await host.Requests.GetAllAsync(new AllRequestsQuery { View = view, Status = status, PageSize = 50 }, default)).TotalCount;

        Assert.Equal(counts.All, await Rows(AdminQuickView.All));
        Assert.Equal(counts.Open, await Rows(AdminQuickView.Open));
        Assert.Equal(counts.Unassigned, await Rows(AdminQuickView.Unassigned));
        Assert.Equal(counts.WaitingForApproval, await Rows(AdminQuickView.WaitingForApproval));
        Assert.Equal(counts.ApprovalWaitingTooLong, await Rows(AdminQuickView.ApprovalWaitingTooLong));
        Assert.Equal(counts.AtRisk, await Rows(AdminQuickView.AtRisk));
        Assert.Equal(counts.Overdue, await Rows(AdminQuickView.Overdue));
        Assert.Equal(counts.Reopened, await Rows(AdminQuickView.Reopened));
        Assert.Equal(counts.Resolved, await Rows(AdminQuickView.All, RequestStatus.Resolved));
        Assert.Equal(counts.ReassignAsked, await Rows(AdminQuickView.ReassignAsked));
        Assert.Equal(counts.RequesterReplied, await Rows(AdminQuickView.RequesterReplied));
        Assert.Equal(await host.Requests.GetAllSummaryAsync(default), counts);
    }

    [Fact]
    public async Task Open_outages_are_listed_with_their_assignee_and_priority_and_resolved_ones_are_counted()
    {
        var host = await CreateAsync();
        var open = await host.RaiseOutageAsync(Neha);
        var closed = await host.RaiseOutageAsync(Sam);
        await host.StartAsync(closed);
        await host.ResolveAsync(closed);
        await host.RaiseHardwareAsync(Sam);

        var dashboard = await DashboardAsync(host);

        var outage = Assert.Single(dashboard.OpenOutages);
        Assert.Equal(open, outage.Id);
        Assert.Equal("Neha Assignee", outage.AssigneeName);
        Assert.Equal(Priority.High, outage.Priority);
        Assert.Equal(1, dashboard.ResolvedOutages);
    }

    [Fact]
    public async Task Workload_lists_each_active_assignee_with_open_and_overdue_counts_and_availability()
    {
        var host = await CreateAsync();
        var first = await host.RaiseHardwareAsync(Sam);
        await host.StartAsync(first);
        host.Clock.Advance(TimeSpan.FromHours(10));
        await host.RaiseHardwareAsync(Sam);
        var neha = await host.Db.Users.SingleAsync(user => user.Id == Neha);
        neha.IsAvailable = false;
        await host.Db.SaveChangesAsync();
        host.Clock.Advance(TimeSpan.FromHours(20)); // the first is 30 hours old, the second 20

        var workload = (await DashboardAsync(host)).Workload;

        Assert.Equal(new WorkloadDto(Sam, "Sam Assignee", true, 2, 1), workload.Single(item => item.AssigneeId == Sam));
        Assert.Equal(new WorkloadDto(Neha, "Neha Assignee", false, 0, 0), workload.Single(item => item.AssigneeId == Neha));
    }

    [Fact]
    public async Task Vpn_access_ending_within_the_window_is_listed_soonest_first()
    {
        var host = await CreateAsync();
        host.Clock.SetUtcNow(new DateTimeOffset(2026, 12, 30, 9, 0, 0, TimeSpan.Zero));
        var soon = await host.RaiseVpnAsync();
        var sooner = await host.RaiseVpnAsync();
        var far = await host.RaiseVpnAsync();
        var past = await host.RaiseVpnAsync();
        var requests = await host.Db.Requests.ToListAsync();
        requests.Single(item => item.Id == soon.Id).VpnExpiryDate = new DateOnly(2027, 1, 8);
        requests.Single(item => item.Id == sooner.Id).VpnExpiryDate = new DateOnly(2026, 12, 31);
        requests.Single(item => item.Id == far.Id).VpnExpiryDate = new DateOnly(2027, 3, 1);
        requests.Single(item => item.Id == past.Id).VpnExpiryDate = new DateOnly(2026, 12, 29);
        await host.Db.SaveChangesAsync();

        var dashboard = await DashboardAsync(host);

        Assert.Equal([sooner.Id, soon.Id], dashboard.ExpiringVpn.Select(item => item.RequestId));
        Assert.Equal([1, 9], dashboard.ExpiringVpn.Select(item => item.DaysLeft));
        Assert.Equal(14, dashboard.VpnExpiringWithinDays);
    }

    [Fact]
    public async Task The_average_time_to_resolve_counts_from_raising_to_resolving()
    {
        var host = await CreateAsync();
        var one = await host.RaiseHardwareAsync(Sam);
        await host.StartAsync(one);
        var two = await host.RaiseHardwareAsync(Sam);
        await host.StartAsync(two);
        host.Clock.Advance(TimeSpan.FromHours(2));
        await host.ResolveAsync(one);
        host.Clock.Advance(TimeSpan.FromHours(2));
        await host.ResolveAsync(two);

        Assert.Equal(180, (await DashboardAsync(host)).AverageResolveMinutes);
    }

    [Fact]
    public async Task Volumes_are_zero_filled_per_day_and_split_by_sub_category()
    {
        var host = await CreateAsync();
        host.Clock.SetUtcNow(new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.Zero));
        var first = await host.RaiseHardwareAsync(Sam);
        await host.StartAsync(first);
        host.Clock.Advance(TimeSpan.FromHours(3));
        await host.ResolveAsync(first);
        host.Clock.SetUtcNow(new DateTimeOffset(2026, 12, 3, 9, 0, 0, TimeSpan.Zero));
        await host.RaiseHardwareAsync(Sam);
        await host.RaiseOutageAsync(Neha);

        var report = await host.Reports.GetVolumesAsync(new VolumeReportQuery { From = new DateOnly(2026, 11, 30), To = new DateOnly(2026, 12, 4) }, default);

        Assert.Equal(new DateOnly(2026, 11, 30), report.Points.First().PeriodStart);
        Assert.Equal(5, report.Points.Count);
        Assert.Equal([0, 1, 0, 2, 0], report.Points.Select(item => item.Created));
        Assert.Equal([0, 1, 0, 0, 0], report.Points.Select(item => item.Resolved));
        Assert.Equal((3, 1, 33), (report.Created, report.Resolved, report.CompletionPercent));
        Assert.Equal(180, report.AverageResolveMinutes);
        var hardware = report.BySubCategory.Single(item => item.Name == "Hardware");
        Assert.Equal((2, 1, 50, 180), (hardware.Created, hardware.ResolvedOfCreated, hardware.CompletionPercent, hardware.AverageResolveMinutes));
        var outage = report.BySubCategory.Single(item => item.Name == "Server / Network Outage");
        Assert.Equal((1, 0, 0), (outage.Created, outage.ResolvedOfCreated, outage.CompletionPercent));
        Assert.Null(outage.AverageResolveMinutes);
    }

    [Fact]
    public async Task Weekly_volumes_start_on_Monday_and_only_count_days_inside_the_range()
    {
        var host = await CreateAsync();
        host.Clock.SetUtcNow(new DateTimeOffset(2026, 12, 8, 9, 0, 0, TimeSpan.Zero)); // Tuesday
        await host.RaiseHardwareAsync(Sam);
        host.Clock.SetUtcNow(new DateTimeOffset(2026, 12, 15, 9, 0, 0, TimeSpan.Zero));
        await host.RaiseHardwareAsync(Sam);
        await host.RaiseHardwareAsync(Sam);

        var report = await host.Reports.GetVolumesAsync(new VolumeReportQuery { From = new DateOnly(2026, 12, 9), To = new DateOnly(2026, 12, 20), Granularity = ReportGranularity.Week }, default);

        Assert.Equal([new DateOnly(2026, 12, 7), new DateOnly(2026, 12, 14)], report.Points.Select(item => item.PeriodStart));
        Assert.Equal([0, 2], report.Points.Select(item => item.Created)); // Tuesday the 8th is before the range
    }

    private static Task<VolumeReportDto> VolumesAsync(WorkflowTestHost host, DateOnly from, DateOnly to) =>
        host.Reports.GetVolumesAsync(new VolumeReportQuery { From = from, To = to }, default);

    private static async Task<int> ResolvedAfterAsync(WorkflowTestHost host, DateTimeOffset raised, TimeSpan took)
    {
        host.Clock.SetUtcNow(raised);
        var id = await host.RaiseHardwareAsync(Sam);
        await host.StartAsync(id);
        host.Clock.Advance(took);
        await host.ResolveAsync(id);
        return id;
    }

    [Fact]
    public async Task The_report_sets_the_range_beside_the_stretch_of_equal_length_just_before_it()
    {
        var host = await CreateAsync();
        await ResolvedAfterAsync(host, new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.Zero), TimeSpan.FromHours(3));
        await ResolvedAfterAsync(host, new DateTimeOffset(2026, 12, 5, 9, 0, 0, TimeSpan.Zero), TimeSpan.FromHours(30));
        host.Clock.SetUtcNow(new DateTimeOffset(2026, 12, 6, 18, 0, 0, TimeSpan.Zero));
        await host.RaiseHardwareAsync(Sam);

        var report = await VolumesAsync(host, new DateOnly(2026, 12, 4), new DateOnly(2026, 12, 10));

        Assert.Equal((2, 1, 50, 1800), (report.Created, report.Resolved, report.CompletionPercent, report.AverageResolveMinutes));
        Assert.Equal((new DateOnly(2026, 11, 27), new DateOnly(2026, 12, 3)), (report.Previous.From, report.Previous.To));
        Assert.Equal((1, 1, 100, 180), (report.Previous.Created, report.Previous.Resolved, report.Previous.CompletionPercent, report.Previous.AverageResolveMinutes));
    }

    [Fact]
    public async Task The_previous_stretch_is_as_long_as_the_range_whatever_its_length()
    {
        var host = await CreateAsync();

        var oneDay = await VolumesAsync(host, new DateOnly(2026, 12, 10), new DateOnly(2026, 12, 10));
        var thirty = await host.Reports.GetVolumesAsync(new VolumeReportQuery(), default);

        Assert.Equal((new DateOnly(2026, 12, 9), new DateOnly(2026, 12, 9)), (oneDay.Previous.From, oneDay.Previous.To));
        Assert.Equal((new DateOnly(2026, 10, 3), new DateOnly(2026, 11, 1)), (thirty.Previous.From, thirty.Previous.To));
        Assert.Equal(30, thirty.Previous.To.DayNumber - thirty.Previous.From.DayNumber + 1);
    }

    [Fact]
    public async Task A_stretch_with_nothing_in_it_has_zero_counts_and_no_percentages()
    {
        var host = await CreateAsync();

        var report = await host.Reports.GetVolumesAsync(new VolumeReportQuery(), default);

        Assert.Equal((0, 0), (report.Previous.Created, report.Previous.Resolved));
        Assert.Null(report.Previous.CompletionPercent);
        Assert.Null(report.Previous.AverageResolveMinutes);
        Assert.Null(report.Previous.SlaMetPercent);
        Assert.Null(report.Previous.SatisfactionAverage);
        Assert.Equal(0, report.Previous.SatisfactionCount);
        Assert.Null(report.SlaMetPercent);
        Assert.Null(report.SatisfactionAverage);
    }

    [Fact]
    public async Task The_SLA_met_share_is_the_requests_resolved_within_their_target_out_of_those_resolved_in_the_range()
    {
        var host = await CreateAsync();
        await ResolvedAfterAsync(host, new DateTimeOffset(2026, 12, 2, 9, 0, 0, TimeSpan.Zero), TimeSpan.FromHours(3)); // within the 24 hour target
        await ResolvedAfterAsync(host, new DateTimeOffset(2026, 12, 3, 9, 0, 0, TimeSpan.Zero), TimeSpan.FromHours(30)); // past it
        await ResolvedAfterAsync(host, new DateTimeOffset(2026, 12, 6, 9, 0, 0, TimeSpan.Zero), TimeSpan.FromHours(2)); // within it
        await ResolvedAfterAsync(host, new DateTimeOffset(2026, 12, 20, 9, 0, 0, TimeSpan.Zero), TimeSpan.FromHours(40)); // after the range

        var report = await VolumesAsync(host, new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 10));

        Assert.Equal(3, report.Resolved);
        Assert.Equal(67, report.SlaMetPercent);
        Assert.Null(report.Previous.SlaMetPercent);
    }

    [Fact]
    public async Task A_request_that_ran_exactly_to_its_target_met_it()
    {
        var host = await CreateAsync();
        await ResolvedAfterAsync(host, new DateTimeOffset(2026, 12, 2, 9, 0, 0, TimeSpan.Zero), TimeSpan.FromHours(24));

        var report = await VolumesAsync(host, new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 10));

        Assert.Equal(100, report.SlaMetPercent);
    }

    [Fact]
    public async Task Satisfaction_counts_only_the_ratings_given_in_each_stretch()
    {
        var host = await CreateAsync();
        var early = await ResolvedAfterAsync(host, new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.Zero), TimeSpan.FromHours(3));
        await host.Ratings.RateAsync(Ravi, Roles.Requester, early, new RateRequestDto(5, null), default);
        var late = await ResolvedAfterAsync(host, new DateTimeOffset(2026, 12, 5, 9, 0, 0, TimeSpan.Zero), TimeSpan.FromHours(3));
        await host.Ratings.RateAsync(Ravi, Roles.Requester, late, new RateRequestDto(4, null), default);
        var other = await ResolvedAfterAsync(host, new DateTimeOffset(2026, 12, 6, 9, 0, 0, TimeSpan.Zero), TimeSpan.FromHours(3));
        await host.Ratings.RateAsync(Ravi, Roles.Requester, other, new RateRequestDto(3, null), default);

        var report = await VolumesAsync(host, new DateOnly(2026, 12, 4), new DateOnly(2026, 12, 10));

        Assert.Equal((3.5, 2), (report.SatisfactionAverage, report.SatisfactionCount));
        Assert.Equal((5.0, 1), (report.Previous.SatisfactionAverage, report.Previous.SatisfactionCount));
    }

    [Fact]
    public async Task An_empty_range_has_no_completion_rate_and_no_average()
    {
        var host = await CreateAsync();

        var report = await host.Reports.GetVolumesAsync(new VolumeReportQuery(), default);

        Assert.Equal((0, 0), (report.Created, report.Resolved));
        Assert.Null(report.CompletionPercent);
        Assert.Null(report.AverageResolveMinutes);
        Assert.Empty(report.BySubCategory);
        Assert.Equal(30, report.Points.Count);
        Assert.Equal(new DateOnly(2026, 12, 1), report.To);
    }

    public class VolumeReportQueryValidation
    {
        private static readonly VolumeReportQueryValidator Validator = new();

        [Fact]
        public void A_normal_range_is_valid() =>
            Validator.TestValidate(new VolumeReportQuery { From = new DateOnly(2026, 11, 1), To = new DateOnly(2026, 12, 1) }).ShouldNotHaveAnyValidationErrors();

        [Fact]
        public void No_dates_at_all_is_valid() => Validator.TestValidate(new VolumeReportQuery()).ShouldNotHaveAnyValidationErrors();

        [Fact]
        public void An_end_before_the_start_is_refused() =>
            Validator.TestValidate(new VolumeReportQuery { From = new DateOnly(2026, 12, 2), To = new DateOnly(2026, 12, 1) })
                .ShouldHaveValidationErrorFor(query => query.To)
                .WithErrorMessage("The end date must not be before the start date.");

        [Fact]
        public void More_than_a_year_is_refused() =>
            Validator.TestValidate(new VolumeReportQuery { From = new DateOnly(2025, 1, 1), To = new DateOnly(2026, 12, 1) })
                .ShouldHaveValidationErrorFor("To");

        [Fact]
        public void An_unknown_granularity_is_refused() =>
            Validator.TestValidate(new VolumeReportQuery { Granularity = (ReportGranularity)9 }).ShouldHaveValidationErrorFor(query => query.Granularity);
    }


    [Fact]
    public async Task The_dashboard_counts_how_often_the_AI_help_was_shown_and_followed_over_the_last_thirty_days()
    {
        var host = await CreateAsync();
        var now = host.Clock.GetUtcNow();
        host.Db.AiInteractions.AddRange(
            new AiInteraction { Kind = AiInteractionKind.Intake, UserId = Ravi, Provider = "Gemini", Outcome = AiInteractionOutcome.Used, CreatedAt = now.AddDays(-2) },
            new AiInteraction { Kind = AiInteractionKind.Intake, UserId = Ravi, Provider = "Gemini", Outcome = AiInteractionOutcome.Shown, CreatedAt = now.AddDays(-3) },
            new AiInteraction { Kind = AiInteractionKind.Intake, UserId = Priya, Provider = "RuleBased", IsFallback = true, Outcome = AiInteractionOutcome.Shown, CreatedAt = now.AddDays(-4) },
            new AiInteraction { Kind = AiInteractionKind.Intake, UserId = Priya, Provider = "Gemini", Outcome = AiInteractionOutcome.Used, CreatedAt = now.AddDays(-31) },
            new AiInteraction { Kind = AiInteractionKind.AssigneeSuggestion, UserId = Asha, Provider = "Gemini", Outcome = AiInteractionOutcome.Used, CreatedAt = now.AddDays(-1) },
            new AiInteraction { Kind = AiInteractionKind.AssigneeSuggestion, UserId = Asha, Provider = "Gemini", Outcome = AiInteractionOutcome.Shown, CreatedAt = now.AddDays(-1) },
            new AiInteraction { Kind = AiInteractionKind.PrioritySuggestion, UserId = Asha, Provider = "Gemini", Outcome = AiInteractionOutcome.Used, CreatedAt = now.AddDays(-1) },
            new AiInteraction { Kind = AiInteractionKind.PrioritySuggestion, UserId = Asha, Provider = "RuleBased", IsFallback = true, Outcome = AiInteractionOutcome.Shown, CreatedAt = now.AddDays(-2) },
            new AiInteraction { Kind = AiInteractionKind.PrioritySuggestion, UserId = Asha, Provider = "Gemini", Outcome = AiInteractionOutcome.Shown, CreatedAt = now.AddDays(-45) },
            new AiInteraction { Kind = AiInteractionKind.CatchUp, UserId = Asha, Provider = "Gemini", Outcome = AiInteractionOutcome.Shown, CreatedAt = now.AddDays(-1) },
            new AiInteraction { Kind = AiInteractionKind.CatchUp, UserId = Asha, Provider = "Gemini", Outcome = AiInteractionOutcome.Shown, CreatedAt = now.AddDays(-3) },
            new AiInteraction { Kind = AiInteractionKind.CatchUp, UserId = Asha, Provider = "Gemini", Outcome = AiInteractionOutcome.Shown, CreatedAt = now.AddDays(-60) },
            new AiInteraction { Kind = AiInteractionKind.ReplyDraft, UserId = Asha, Provider = "Gemini", Outcome = AiInteractionOutcome.Used, CreatedAt = now.AddDays(-2) },
            new AiInteraction { Kind = AiInteractionKind.ReplyDraft, UserId = Asha, Provider = "Gemini", Outcome = AiInteractionOutcome.Shown, CreatedAt = now.AddDays(-2) },
            new AiInteraction { Kind = AiInteractionKind.Digest, UserId = Asha, Provider = "Gemini", Outcome = AiInteractionOutcome.Shown, CreatedAt = now.AddDays(-1) },
            new AiInteraction { Kind = AiInteractionKind.Digest, UserId = Asha, Provider = "RuleBased", IsFallback = true, Outcome = AiInteractionOutcome.Shown, CreatedAt = now.AddDays(-5) },
            new AiInteraction { Kind = AiInteractionKind.Digest, UserId = Asha, Provider = "Gemini", Outcome = AiInteractionOutcome.Shown, CreatedAt = now.AddDays(-40) });
        await host.Db.SaveChangesAsync();

        var usage = (await DashboardAsync(host)).AiUsage;

        Assert.Equal(new AiUsageDto(30, true, 3, 1, true, 2, 1, true, 2, 1, 2, 2, 1, true, 2), usage);
    }

    [Fact]
    public async Task The_dashboard_has_no_AI_figures_when_every_AI_feature_is_off()
    {
        var host = await CreateAsync();
        var off = new Moq.Mock<IAiFeatures>();
        var reports = new ReportService(host.Db, host.Settings, host.Clock, off.Object);

        Assert.Null((await reports.GetDashboardAsync(default)).AiUsage);
    }

    [Fact]
    public async Task The_dashboard_still_shows_the_AI_figures_when_only_the_request_help_is_on()
    {
        var host = await CreateAsync();
        var onlyWorkbench = new Moq.Mock<IAiFeatures>();
        onlyWorkbench.SetupGet(item => item.WorkbenchEnabled).Returns(true);
        var reports = new ReportService(host.Db, host.Settings, host.Clock, onlyWorkbench.Object);

        var usage = (await reports.GetDashboardAsync(default)).AiUsage;

        Assert.Equal(new AiUsageDto(30, false, 0, 0, false, 0, 0, true, 0, 0, 0, 0, 0, false, 0), usage);
    }

    [Fact]
    public async Task The_dashboard_still_shows_the_AI_figures_when_only_the_digest_is_on()
    {
        var host = await CreateAsync();
        var onlyDigest = new Moq.Mock<IAiFeatures>();
        onlyDigest.SetupGet(item => item.DigestEnabled).Returns(true);
        var reports = new ReportService(host.Db, host.Settings, host.Clock, onlyDigest.Object);

        var usage = (await reports.GetDashboardAsync(default)).AiUsage;

        Assert.Equal(new AiUsageDto(30, false, 0, 0, false, 0, 0, false, 0, 0, 0, 0, 0, true, 0), usage);
    }
}
