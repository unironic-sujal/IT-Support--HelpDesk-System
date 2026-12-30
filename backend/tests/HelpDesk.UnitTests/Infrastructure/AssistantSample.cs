using HelpDesk.Api.Domain.Enums;
using HelpDesk.Api.Infrastructure.Ai;

namespace HelpDesk.UnitTests.Infrastructure;

/// <summary>Small builders for the assistant's facts, so a test says only what matters to it.</summary>
public static class AssistantSample
{
    public static AssistantTicket Ticket(
        string handle = "[REQ_1]",
        string title = "Laptop will not boot",
        Priority priority = Priority.Medium,
        string status = "In Progress",
        SlaState sla = SlaState.OnTrack,
        string due = "on track, 3h left",
        int rank = 1,
        bool waiting = false,
        bool today = false,
        bool outage = false,
        string? waitingOn = null,
        IReadOnlyList<string>? reasons = null,
        IReadOnlyList<AssistantNote>? notes = null,
        string? resolved = null,
        string requester = "[NAME_1]",
        bool answered = false,
        AssistantReassignAsk? reassign = null,
        int? rating = null,
        string? feedback = null) =>
        new(
            handle,
            title,
            requester,
            "Hardware",
            priority,
            status,
            sla,
            due,
            null,
            "2026-12-01 09:00",
            "2026-12-01 09:30",
            "2026-12-01 10:00",
            today,
            waiting,
            outage,
            0,
            waitingOn,
            rank,
            reasons ?? [],
            notes ?? [],
            resolved,
            Rating: rating,
            Feedback: feedback,
            HoldAnswered: answered,
            Reassign: reassign);

    public static AssistantNote Note(string text, ThreadVoice voice = ThreadVoice.Requester, bool isNew = true, string when = "2026-12-01 10:00", string? about = null) =>
        new(voice, when, text, isNew, about);

    public static AssistantWorkspace Workspace(IReadOnlyList<AssistantTicket> open, IReadOnlyList<AssistantTicket>? resolved = null, AssistantCounts? counts = null, AssistantSelf? self = null) =>
        new(
            "2026-12-01 10:30",
            "Tuesday 1 December 2026",
            "Times are in the Assignee's local time (UTC+00:00).",
            counts ?? new AssistantCounts(open.Count, 0, open.Count, 0, 0, 0, 0, 0, 0, 0),
            open,
            0,
            resolved ?? [],
            14,
            ["Critical 4h", "High 8h", "Medium 1d", "Low 3d"],
            self);

    public static AssistantRequest Ask(string question, AssistantWorkspace workspace, bool lastRound = false, IReadOnlyList<AssistantThread>? threads = null) =>
        new([new AssistantMessage(true, question)], workspace, threads ?? [], lastRound);

    public static AssistantTurn Answer(string text, params string[] references) => new(true, text, references, [], null);
}
