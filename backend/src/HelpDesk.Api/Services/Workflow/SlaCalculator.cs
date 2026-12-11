using HelpDesk.Api.Domain.Entities;
using HelpDesk.Api.Domain.Enums;

namespace HelpDesk.Api.Services.Workflow;

/// <summary>How a request stands against its target at one moment.</summary>
public sealed record SlaSnapshot(
    SlaState State,
    DateTimeOffset? DueAt,
    int TargetMinutes,
    int UsedMinutes,
    int RemainingMinutes);

/// <summary>
/// The SLA clock (US-14.4). It counts active time only: it runs in New and In Progress, pauses while
/// Blocked / Waiting, stops on Resolved and resumes on Reopen. Time is always passed in, never read here.
/// </summary>
public static class SlaCalculator
{
    /// <summary>Starts or resumes the clock. Does nothing when it is already running.</summary>
    public static void Start(Request request, DateTimeOffset now, int atRiskPercent)
    {
        if (request.SlaRunStartedAt is not null)
        {
            return;
        }

        request.SlaRunStartedAt = now;
        Schedule(request, now, atRiskPercent);
    }

    /// <summary>Stops the clock and keeps the time used so far. Does nothing when it is not running.</summary>
    public static void Pause(Request request, DateTimeOffset now)
    {
        if (request.SlaRunStartedAt is not { } startedAt)
        {
            return;
        }

        request.SlaConsumedSeconds += ElapsedSeconds(startedAt, now);
        request.SlaRunStartedAt = null;
        request.SlaAtRiskAt = null;
        request.SlaDueAt = null;
    }

    /// <summary>A priority change: keeps the time already used and works out the dates against the new target.</summary>
    public static void Retarget(Request request, int targetMinutes, DateTimeOffset now, int atRiskPercent)
    {
        var running = request.SlaRunStartedAt is not null;
        Pause(request, now);
        request.SlaTargetMinutes = targetMinutes;

        if (running)
        {
            Start(request, now, atRiskPercent);
        }
    }

    public static SlaSnapshot Evaluate(Request request, DateTimeOffset now, int atRiskPercent)
    {
        var targetSeconds = TargetSeconds(request);
        var used = (long)request.SlaConsumedSeconds;
        if (request.SlaRunStartedAt is { } startedAt)
        {
            used += ElapsedSeconds(startedAt, now);
        }

        var state = request.Status switch
        {
            RequestStatus.Resolved => used <= targetSeconds ? SlaState.Met : SlaState.Breached,
            RequestStatus.BlockedWaitingForApproval => SlaState.Paused,
            _ when used >= targetSeconds => SlaState.Overdue,
            _ when used >= AtRiskSeconds(targetSeconds, atRiskPercent) => SlaState.AtRisk,
            _ => SlaState.OnTrack,
        };

        var dueAt = request.Status is RequestStatus.Resolved or RequestStatus.BlockedWaitingForApproval
            ? null
            : request.SlaDueAt;

        return new SlaSnapshot(
            state,
            dueAt,
            request.SlaTargetMinutes,
            (int)(used / 60),
            (int)((targetSeconds - used) / 60));
    }

    private static void Schedule(Request request, DateTimeOffset now, int atRiskPercent)
    {
        var targetSeconds = TargetSeconds(request);
        var untilDue = Math.Max(0, targetSeconds - request.SlaConsumedSeconds);
        var untilAtRisk = Math.Max(0, AtRiskSeconds(targetSeconds, atRiskPercent) - request.SlaConsumedSeconds);

        request.SlaDueAt = now.AddSeconds(untilDue);
        request.SlaAtRiskAt = now.AddSeconds(untilAtRisk);
    }

    private static long TargetSeconds(Request request) => request.SlaTargetMinutes * 60L;

    private static long AtRiskSeconds(long targetSeconds, int atRiskPercent) => targetSeconds * atRiskPercent / 100;

    private static int ElapsedSeconds(DateTimeOffset from, DateTimeOffset to) => (int)Math.Max(0, (to - from).TotalSeconds);
}
