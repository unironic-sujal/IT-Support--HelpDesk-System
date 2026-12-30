using HelpDesk.Api.Domain.Entities;
using HelpDesk.Api.Domain.Enums;
using HelpDesk.Api.Services.Workflow;

namespace HelpDesk.Api.Services;

/// <summary>
/// Which history a role may read. Who should handle a request, and why someone would rather not, is between support staff, like an
/// internal note: a Requester or an approver reads the history without it.
/// </summary>
public static class RequestHistoryVisibility
{
    public static IQueryable<RequestHistory> VisibleTo(this IQueryable<RequestHistory> source, string role) =>
        RequestPermissions.IsStaff(role)
            ? source
            : source.Where(entry => entry.EventType != HistoryEventType.ReassignAsked
                && entry.EventType != HistoryEventType.ReassignDeclined
                && entry.EventType != HistoryEventType.ReassignWithdrawn);
}
