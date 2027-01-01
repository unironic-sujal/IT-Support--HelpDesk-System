using HelpDesk.Api.Data;
using HelpDesk.Api.Domain.Constants;
using HelpDesk.Api.Domain.Entities;
using HelpDesk.Api.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace HelpDesk.Api.Services;

public interface IAssignmentService
{
    /// <summary>
    /// Picks the available Assignee linked to the request's sub-category with the fewest open requests and sets it on
    /// the request, with a history entry. Ties go to the Assignee assigned least recently (DD-17). Nothing is saved:
    /// the caller saves, in the same transaction as the count (US-8.1 AC5). Returns the Assignee's name, or null when
    /// nobody is available and the request stays New and unassigned (US-8.3).
    /// </summary>
    Task<string?> AssignAsync(Request request, DateTimeOffset now, CancellationToken cancellationToken);

    /// <summary>
    /// Counts each candidate's open requests, picks one and saves everything pending (the request and the caller's other
    /// changes) inside one transaction, behind a database lock, so two requests decided or created at the same moment
    /// cannot both pick the same Assignee (US-8.1 AC5). <paramref name="afterAssign"/> runs once the Assignee is known
    /// (or is null) and before the save, so the caller can set the status that depends on it.
    /// </summary>
    Task<string?> SaveWithAssignmentAsync(Request request, DateTimeOffset now, Action<string?>? afterAssign, CancellationToken cancellationToken);
}

public sealed class AssignmentService(AppDbContext db) : IAssignmentService
{
    public async Task<string?> SaveWithAssignmentAsync(Request request, DateTimeOffset now, Action<string?>? afterAssign, CancellationToken cancellationToken)
    {
        if (!db.Database.IsRelational())
        {
            var name = await AssignAsync(request, now, cancellationToken);
            afterAssign?.Invoke(name);
            await db.SaveChangesAsync(cancellationToken);
            return name;
        }

        string? assigned = null;
        var chosen = false;

        // When the connection drops, the whole transaction runs again. The choice is made once and the changes count as saved only after
        // the commit, so a second run saves the same rows and not a second assignment.
        await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            await db.Database.ExecuteSqlRawAsync(
                "EXEC sp_getapplock @Resource = 'HelpDesk.AutoAssign', @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 10000;",
                cancellationToken);

            if (!chosen)
            {
                assigned = await AssignAsync(request, now, cancellationToken);
                afterAssign?.Invoke(assigned);
                chosen = true;
            }

            await db.SaveChangesAsync(acceptAllChangesOnSuccess: false, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        });
        db.ChangeTracker.AcceptAllChanges();
        return assigned;
    }

    public async Task<string?> AssignAsync(Request request, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var subCategoryId = request.SubCategoryId;

        var chosen = await db.Users
            .Where(user => user.IsActive
                && user.IsAvailable
                && db.AssigneeSubCategories.Any(link => link.AssigneeId == user.Id && link.SubCategoryId == subCategoryId)
                && db.UserRoles.Any(userRole => userRole.UserId == user.Id
                    && db.Roles.Any(role => role.Id == userRole.RoleId && role.Name == Roles.Assignee)))
            .Select(user => new
            {
                User = user,
                Open = db.Requests.Count(item => item.AssigneeId == user.Id && item.Status != RequestStatus.Resolved),
            })
            .OrderBy(candidate => candidate.Open)
            .ThenBy(candidate => candidate.User.LastAssignedAt)
            .ThenBy(candidate => candidate.User.Id)
            .FirstOrDefaultAsync(cancellationToken);

        if (chosen is null)
        {
            return null;
        }

        request.AssigneeId = chosen.User.Id;
        request.AssignedAt = now;
        chosen.User.LastAssignedAt = now;

        db.RequestHistories.Add(new RequestHistory
        {
            Request = request,
            EventType = HistoryEventType.Assigned,
            NewValue = chosen.User.FullName,
            Reason = "Assigned automatically",
            ActorUserId = null,
            CreatedAt = now,
        });

        return chosen.User.FullName;
    }
}
