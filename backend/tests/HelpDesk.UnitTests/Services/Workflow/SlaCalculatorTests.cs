using HelpDesk.Api.Domain.Entities;
using HelpDesk.Api.Domain.Enums;
using HelpDesk.Api.Services.Workflow;
using Xunit;

namespace HelpDesk.UnitTests.Services.Workflow;

public class SlaCalculatorTests
{
    private const int AtRisk = 80;
    private static readonly DateTimeOffset T0 = new(2026, 12, 1, 9, 0, 0, TimeSpan.Zero);

    private static Request NewRequest(int targetMinutes = 480, RequestStatus status = RequestStatus.New) =>
        new() { SlaTargetMinutes = targetMinutes, Status = status };

    [Fact]
    public void Start_sets_the_run_start_the_at_risk_time_and_the_due_time()
    {
        var request = NewRequest(480);

        SlaCalculator.Start(request, T0, AtRisk);

        Assert.Equal(T0, request.SlaRunStartedAt);
        Assert.Equal(T0.AddHours(8), request.SlaDueAt);
        Assert.Equal(T0.AddMinutes(384), request.SlaAtRiskAt);
    }

    [Fact]
    public void Start_while_already_running_keeps_the_original_times()
    {
        var request = NewRequest();
        SlaCalculator.Start(request, T0, AtRisk);

        SlaCalculator.Start(request, T0.AddHours(1), AtRisk);

        Assert.Equal(T0, request.SlaRunStartedAt);
        Assert.Equal(T0.AddHours(8), request.SlaDueAt);
    }

    [Fact]
    public void Pause_keeps_the_time_used_and_clears_the_dates()
    {
        var request = NewRequest();
        SlaCalculator.Start(request, T0, AtRisk);

        SlaCalculator.Pause(request, T0.AddMinutes(90));

        Assert.Equal(90 * 60, request.SlaConsumedSeconds);
        Assert.Null(request.SlaRunStartedAt);
        Assert.Null(request.SlaDueAt);
        Assert.Null(request.SlaAtRiskAt);
    }

    [Fact]
    public void Resume_counts_only_the_active_time_so_the_due_time_moves_later()
    {
        var request = NewRequest(480);
        SlaCalculator.Start(request, T0, AtRisk);
        SlaCalculator.Pause(request, T0.AddHours(2));

        var resumedAt = T0.AddHours(30);
        SlaCalculator.Start(request, resumedAt, AtRisk);

        Assert.Equal(resumedAt.AddHours(6), request.SlaDueAt);
        Assert.Equal(resumedAt.AddMinutes(264), request.SlaAtRiskAt);
    }

    [Fact]
    public void Pause_when_not_running_changes_nothing()
    {
        var request = NewRequest();

        SlaCalculator.Pause(request, T0);

        Assert.Equal(0, request.SlaConsumedSeconds);
    }

    [Theory]
    [InlineData(0, SlaState.OnTrack)]
    [InlineData(383, SlaState.OnTrack)]
    [InlineData(384, SlaState.AtRisk)]
    [InlineData(479, SlaState.AtRisk)]
    [InlineData(480, SlaState.Overdue)]
    [InlineData(2000, SlaState.Overdue)]
    public void A_running_request_moves_from_on_track_to_at_risk_at_80_percent_and_overdue_at_100_percent(int minutes, SlaState expected)
    {
        var request = NewRequest(480, RequestStatus.InProgress);
        SlaCalculator.Start(request, T0, AtRisk);

        var snapshot = SlaCalculator.Evaluate(request, T0.AddMinutes(minutes), AtRisk);

        Assert.Equal(expected, snapshot.State);
        Assert.Equal(minutes, snapshot.UsedMinutes);
        Assert.Equal(480 - minutes, snapshot.RemainingMinutes);
    }

    [Fact]
    public void A_blocked_request_is_paused_and_its_time_does_not_grow()
    {
        var request = NewRequest(480, RequestStatus.InProgress);
        SlaCalculator.Start(request, T0, AtRisk);
        SlaCalculator.Pause(request, T0.AddMinutes(100));
        request.Status = RequestStatus.BlockedWaitingForApproval;

        var later = SlaCalculator.Evaluate(request, T0.AddDays(5), AtRisk);

        Assert.Equal(SlaState.Paused, later.State);
        Assert.Equal(100, later.UsedMinutes);
        Assert.Null(later.DueAt);
    }

    [Fact]
    public void A_resolved_request_is_met_inside_the_target_and_breached_after_it()
    {
        var met = NewRequest(480, RequestStatus.InProgress);
        SlaCalculator.Start(met, T0, AtRisk);
        SlaCalculator.Pause(met, T0.AddMinutes(480));
        met.Status = RequestStatus.Resolved;

        var breached = NewRequest(480, RequestStatus.InProgress);
        SlaCalculator.Start(breached, T0, AtRisk);
        SlaCalculator.Pause(breached, T0.AddMinutes(481));
        breached.Status = RequestStatus.Resolved;

        Assert.Equal(SlaState.Met, SlaCalculator.Evaluate(met, T0.AddDays(9), AtRisk).State);
        Assert.Equal(SlaState.Breached, SlaCalculator.Evaluate(breached, T0.AddDays(9), AtRisk).State);
    }

    [Fact]
    public void A_priority_change_keeps_the_time_used_and_uses_the_new_target()
    {
        var request = NewRequest(1440, RequestStatus.InProgress);
        SlaCalculator.Start(request, T0, AtRisk);
        var changeAt = T0.AddHours(3);

        SlaCalculator.Retarget(request, 480, changeAt, AtRisk);

        Assert.Equal(480, request.SlaTargetMinutes);
        Assert.Equal(3 * 3600, request.SlaConsumedSeconds);
        Assert.Equal(changeAt, request.SlaRunStartedAt);
        Assert.Equal(changeAt.AddHours(5), request.SlaDueAt);
    }

    [Fact]
    public void A_priority_change_on_a_paused_request_only_changes_the_target()
    {
        var request = NewRequest(1440, RequestStatus.BlockedWaitingForApproval);
        request.SlaConsumedSeconds = 600;

        SlaCalculator.Retarget(request, 240, T0, AtRisk);

        Assert.Equal(240, request.SlaTargetMinutes);
        Assert.Null(request.SlaRunStartedAt);
        Assert.Equal(600, request.SlaConsumedSeconds);
    }

    [Fact]
    public void A_priority_change_that_leaves_less_time_than_already_used_is_overdue_at_once()
    {
        var request = NewRequest(1440, RequestStatus.InProgress);
        SlaCalculator.Start(request, T0, AtRisk);
        var changeAt = T0.AddHours(10);

        SlaCalculator.Retarget(request, 240, changeAt, AtRisk);

        Assert.Equal(changeAt, request.SlaDueAt);
        Assert.Equal(SlaState.Overdue, SlaCalculator.Evaluate(request, changeAt, AtRisk).State);
    }
}
