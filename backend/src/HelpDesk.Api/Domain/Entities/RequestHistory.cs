using HelpDesk.Api.Domain.Enums;

namespace HelpDesk.Api.Domain.Entities;

/// <summary>One append-only event in the life of a request. A null actor means the System.</summary>
public class RequestHistory
{
    public long Id { get; set; }

    public int RequestId { get; set; }

    public Request? Request { get; set; }

    public HistoryEventType EventType { get; set; }

    public string? OldValue { get; set; }

    public string? NewValue { get; set; }

    public string? Reason { get; set; }

    public int? ActorUserId { get; set; }

    public ApplicationUser? ActorUser { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}
