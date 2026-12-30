using HelpDesk.Api.Common.Errors;
using HelpDesk.Api.Data;
using HelpDesk.Api.Domain.Constants;
using HelpDesk.Api.Domain.Entities;
using HelpDesk.Api.Domain.Enums;
using HelpDesk.Api.Dtos;
using HelpDesk.Api.Services.Notifications;
using HelpDesk.Api.Services.Workflow;
using Microsoft.EntityFrameworkCore;

namespace HelpDesk.Api.Services;

public interface IRatingService
{
    Task<RequestDetailDto> RateAsync(int userId, string role, int requestId, RateRequestDto dto, CancellationToken cancellationToken);
}

/// <summary>
/// The Requester rates how their request was resolved. Order of refusal as everywhere: 404 when the request is outside
/// the user's visibility, 403 when it is not theirs to rate, 409 when it is not a finished resolution. Rating again while
/// the request is still resolved replaces the earlier rating.
/// </summary>
public sealed class RatingService(AppDbContext db, IRequestService requests, TimeProvider clock, IRequestNotifier notifier) : IRatingService
{
    public async Task<RequestDetailDto> RateAsync(int userId, string role, int requestId, RateRequestDto dto, CancellationToken cancellationToken)
    {
        var request = await db.Requests.FirstOrDefaultAsync(item => item.Id == requestId, cancellationToken);
        if (request is null || !RequestPermissions.CanView(request.RequesterId, request.AssigneeId, userId, role, await db.IsApproverAsync(requestId, userId, cancellationToken)))
        {
            throw new NotFoundException("Request not found.");
        }

        if (role != Roles.Requester || request.RequesterId != userId)
        {
            throw new ForbiddenException("Only the person who raised the request can rate it.");
        }

        if (request.Status != RequestStatus.Resolved || request.ResolutionType != ResolutionType.Completed)
        {
            throw new ConflictException("You can rate a request once support has resolved it.");
        }

        var now = clock.GetUtcNow();
        var comment = string.IsNullOrWhiteSpace(dto.Comment) ? null : dto.Comment.Trim();
        var rating = await db.RequestRatings.FirstOrDefaultAsync(item => item.RequestId == requestId, cancellationToken);
        var before = rating?.Score;
        if (rating is null)
        {
            rating = new RequestRating { RequestId = requestId };
            db.RequestRatings.Add(rating);
        }

        rating.Score = (byte)dto.Score;
        rating.Comment = comment;
        rating.RatedAt = now;

        db.RequestHistories.Add(new RequestHistory
        {
            RequestId = requestId,
            EventType = HistoryEventType.Rated,
            OldValue = before?.ToString(System.Globalization.CultureInfo.InvariantCulture),
            NewValue = dto.Score.ToString(System.Globalization.CultureInfo.InvariantCulture),
            Reason = comment,
            ActorUserId = userId,
            CreatedAt = now,
        });

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (exception.IsDuplicateKey())
        {
            throw new ConflictException("This request was rated a moment ago. Reload it to see the rating.");
        }

        await notifier.RatedAsync(requestId, userId);
        return await requests.GetByIdAsync(userId, role, requestId, cancellationToken);
    }
}
