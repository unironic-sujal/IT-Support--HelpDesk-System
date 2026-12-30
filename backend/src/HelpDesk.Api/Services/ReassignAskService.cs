using HelpDesk.Api.Common.Errors;
using HelpDesk.Api.Data;
using HelpDesk.Api.Domain.Constants;
using HelpDesk.Api.Domain.Entities;
using HelpDesk.Api.Domain.Enums;
using HelpDesk.Api.Dtos;
using HelpDesk.Api.Services.Notifications;
using HelpDesk.Api.Services.Workflow;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace HelpDesk.Api.Services;

public interface IReassignAskService
{
    /// <summary>The Assignee of an open request asks the Admins to give it to someone else.</summary>
    Task<RequestDetailDto> AskAsync(int actorId, string role, int requestId, ReassignAskDto dto, CancellationToken cancellationToken);

    /// <summary>The Assignee takes the question back.</summary>
    Task<RequestDetailDto> WithdrawAsync(int actorId, string role, int requestId, WithdrawReassignAskDto dto, CancellationToken cancellationToken);

    /// <summary>An Admin leaves the request where it is and says why. Saying yes is assigning it, as always.</summary>
    Task<RequestDetailDto> DeclineAsync(int actorId, string role, int requestId, ReassignAskDto dto, CancellationToken cancellationToken);
}

/// <summary>
/// "Ask to reassign". Only an Admin assigns a request (US-8.4), so an Assignee who has the wrong one asks for it here. The order of
/// refusal is the workflow's: 404 outside the user's visibility, 403 for the wrong role, 409 when it does not fit the request's state.
/// </summary>
public sealed class ReassignAskService(AppDbContext db, IRequestService requests, TimeProvider clock, IRequestNotifier notifier) : IReassignAskService
{
    public async Task<RequestDetailDto> AskAsync(int actorId, string role, int requestId, ReassignAskDto dto, CancellationToken cancellationToken)
    {
        var request = await LoadAsync(actorId, role, requestId, dto.RowVersion, cancellationToken);
        EnsureItsAssignee(request, actorId, role);

        if (request.Status == RequestStatus.Resolved)
        {
            throw new ConflictException("A resolved request cannot be reassigned.");
        }

        if (await FindPendingAsync(db, requestId, cancellationToken) is not null)
        {
            throw AlreadyAsked();
        }

        var now = clock.GetUtcNow();
        var ask = new ReassignAsk { RequestId = requestId, AskedById = actorId, Reason = dto.Reason.Trim(), AskedAt = now };
        db.ReassignAsks.Add(ask);
        AddHistory(request, HistoryEventType.ReassignAsked, ask.Reason, actorId, now);

        await SaveAsync(cancellationToken);
        await notifier.ReassignAskedAsync(requestId, ask.Id, actorId);
        return await requests.GetByIdAsync(actorId, role, requestId, cancellationToken);
    }

    public async Task<RequestDetailDto> WithdrawAsync(int actorId, string role, int requestId, WithdrawReassignAskDto dto, CancellationToken cancellationToken)
    {
        var request = await LoadAsync(actorId, role, requestId, dto.RowVersion, cancellationToken);
        EnsureItsAssignee(request, actorId, role);
        var ask = await FindPendingAsync(db, requestId, cancellationToken) ?? throw NothingAsked();

        var now = clock.GetUtcNow();
        Close(ask, ReassignAskOutcome.Withdrawn, actorId, now);
        AddHistory(request, HistoryEventType.ReassignWithdrawn, null, actorId, now);

        await SaveAsync(cancellationToken);
        return await requests.GetByIdAsync(actorId, role, requestId, cancellationToken);
    }

    public async Task<RequestDetailDto> DeclineAsync(int actorId, string role, int requestId, ReassignAskDto dto, CancellationToken cancellationToken)
    {
        var request = await LoadAsync(actorId, role, requestId, dto.RowVersion, cancellationToken);

        if (role != Roles.Admin)
        {
            throw new ForbiddenException("Only an Admin can decide who a request belongs to.");
        }

        var ask = await FindPendingAsync(db, requestId, cancellationToken) ?? throw NothingAsked();

        var now = clock.GetUtcNow();
        var reason = dto.Reason.Trim();
        Close(ask, ReassignAskOutcome.Declined, actorId, now);
        AddHistory(request, HistoryEventType.ReassignDeclined, reason, actorId, now);

        await SaveAsync(cancellationToken);
        await notifier.ReassignDeclinedAsync(requestId, ask.Id, reason, actorId);
        return await requests.GetByIdAsync(actorId, role, requestId, cancellationToken);
    }

    /// <summary>
    /// Ends the pending ask of a request that was just reassigned or closed, if there is one. It only changes the tracked entity: the
    /// caller saves it together with its own change.
    /// </summary>
    public static async Task<ReassignAsk?> ClosePendingAsync(AppDbContext db, int requestId, ReassignAskOutcome outcome, int actorId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var ask = await FindPendingAsync(db, requestId, cancellationToken);
        if (ask is not null)
        {
            Close(ask, outcome, actorId, now);
        }

        return ask;
    }

    private static Task<ReassignAsk?> FindPendingAsync(AppDbContext db, int requestId, CancellationToken cancellationToken) =>
        db.ReassignAsks.FirstOrDefaultAsync(ask => ask.RequestId == requestId && ask.Outcome == ReassignAskOutcome.Pending, cancellationToken);

    private static void Close(ReassignAsk ask, ReassignAskOutcome outcome, int actorId, DateTimeOffset now)
    {
        ask.Outcome = outcome;
        ask.ClosedById = actorId;
        ask.ClosedAt = now;
    }

    private static ConflictException AlreadyAsked() => new("You have already asked for this request to be reassigned.");

    private static ConflictException NothingAsked() => new("Nobody is asking for this request to be reassigned any more. Reload it to see what changed.");

    private static void EnsureItsAssignee(Request request, int actorId, string role)
    {
        if (role != Roles.Assignee || request.AssigneeId != actorId)
        {
            throw new ForbiddenException("Only the Assignee of a request can ask for it to be reassigned.");
        }
    }

    private async Task<Request> LoadAsync(int actorId, string role, int requestId, string? rowVersion, CancellationToken cancellationToken)
    {
        var request = await db.Requests.FirstOrDefaultAsync(item => item.Id == requestId, cancellationToken);
        if (request is null
            || !RequestPermissions.CanView(request.RequesterId, request.AssigneeId, actorId, role, await db.IsApproverAsync(requestId, actorId, cancellationToken)))
        {
            throw new NotFoundException("Request not found.");
        }

        if (rowVersion is not null)
        {
            db.Entry(request).Property(item => item.RowVersion).OriginalValue = Convert.FromBase64String(rowVersion);
        }

        return request;
    }

    /// <summary>Writes the event and touches the request, so its version changes and two people cannot act on the same ask.</summary>
    private void AddHistory(Request request, HistoryEventType type, string? reason, int actorId, DateTimeOffset now)
    {
        request.UpdatedAt = now;
        db.RequestHistories.Add(new RequestHistory { RequestId = request.Id, EventType = type, Reason = reason, ActorUserId = actorId, CreatedAt = now });
    }

    private async Task SaveAsync(CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new ConflictException("This request was changed by someone else. Reload it and try again.");
        }
        catch (DbUpdateException exception) when (exception.InnerException is SqlException { Number: 2601 or 2627 })
        {
            // Asked twice at the same moment: both found nothing pending, and the index lets one of them through.
            throw AlreadyAsked();
        }
    }
}
