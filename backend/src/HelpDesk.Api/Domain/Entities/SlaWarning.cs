using HelpDesk.Api.Domain.Enums;

namespace HelpDesk.Api.Domain.Entities;

/// <summary>
/// A warning sent to an Assignee about the time left on a request. It is kept so that nobody is warned twice about the same thing, even
/// after a restart or with a second instance. The key holds the Assignee, so a request that is handed over warns its new Assignee too, and
/// the target, so a changed priority (a new deadline) can be warned about again. Pausing and resuming the clock is neither.
/// </summary>
public class SlaWarning
{
    public int RequestId { get; set; }

    public Request? Request { get; set; }

    public int AssigneeId { get; set; }

    public ApplicationUser? Assignee { get; set; }

    public SlaWarningKind Kind { get; set; }

    public int TargetMinutes { get; set; }

    public DateTimeOffset SentAt { get; set; }
}
