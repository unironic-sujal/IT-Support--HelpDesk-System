using HelpDesk.Api.Common.Errors;
using HelpDesk.Api.Data;
using HelpDesk.Api.Domain.Constants;
using HelpDesk.Api.Domain.Entities;
using HelpDesk.Api.Dtos;
using HelpDesk.Api.Services.Notifications;
using HelpDesk.Api.Services.Workflow;
using Microsoft.EntityFrameworkCore;

namespace HelpDesk.Api.Services;

public interface ICommentService
{
    Task<IReadOnlyList<CommentDto>> ListAsync(int userId, string role, int requestId, CancellationToken cancellationToken);

    Task<CommentDto> AddAsync(int userId, string role, int requestId, AddCommentDto dto, CancellationToken cancellationToken);
}

/// <summary>Comments and internal notes (US-10.1 to 10.4). Saved as plain text, never edited or deleted (DD-19).</summary>
public sealed class CommentService(AppDbContext db, TimeProvider clock, IRequestNotifier notifier) : ICommentService
{
    public async Task<IReadOnlyList<CommentDto>> ListAsync(int userId, string role, int requestId, CancellationToken cancellationToken)
    {
        _ = await EnsureAccessAsync(userId, role, requestId, cancellationToken);

        var staffView = RequestPermissions.IsStaff(role);

        return await Project(db.RequestComments.AsNoTracking().Where(comment => comment.RequestId == requestId && (staffView || !comment.IsInternal)))
            .ToListAsync(cancellationToken);
    }

    public async Task<CommentDto> AddAsync(int userId, string role, int requestId, AddCommentDto dto, CancellationToken cancellationToken)
    {
        var requesterId = await EnsureAccessAsync(userId, role, requestId, cancellationToken);

        if (!RequestPermissions.IsStaff(role) && requesterId != userId)
        {
            throw new ForbiddenException("Only the requester or support staff can reply on a request.");
        }

        if (dto.IsInternal && !RequestPermissions.IsStaff(role))
        {
            throw new ForbiddenException("Only an Assignee or an Admin can add an internal note.");
        }

        var comment = new RequestComment
        {
            RequestId = requestId,
            AuthorId = userId,
            Body = dto.Body.Trim(),
            IsInternal = dto.IsInternal,
            CreatedAt = clock.GetUtcNow(),
        };

        db.RequestComments.Add(comment);
        await db.SaveChangesAsync(cancellationToken);
        await notifier.CommentAddedAsync(requestId, comment.Id);

        return await Project(db.RequestComments.AsNoTracking().Where(item => item.Id == comment.Id)).SingleAsync(cancellationToken);
    }

    private IQueryable<CommentDto> Project(IQueryable<RequestComment> source) =>
        from comment in source
        join userRole in db.UserRoles on comment.AuthorId equals userRole.UserId
        join authorRole in db.Roles on userRole.RoleId equals authorRole.Id
        orderby comment.CreatedAt, comment.Id
        select new CommentDto(
            comment.Id,
            comment.AuthorId,
            comment.Author!.FullName,
            authorRole.Name!,
            comment.Body,
            comment.IsInternal,
            comment.CreatedAt,
            comment.Kind,
            comment.HoldReason);

    private async Task<int> EnsureAccessAsync(int userId, string role, int requestId, CancellationToken cancellationToken)
    {
        var owner = await db.Requests
            .AsNoTracking()
            .Where(request => request.Id == requestId)
            .Select(request => new { request.RequesterId, request.AssigneeId })
            .FirstOrDefaultAsync(cancellationToken);

        if (owner is null
            || !RequestPermissions.CanView(owner.RequesterId, owner.AssigneeId, userId, role, await db.IsApproverAsync(requestId, userId, cancellationToken)))
        {
            throw new NotFoundException("Request not found.");
        }

        return owner.RequesterId;
    }
}
