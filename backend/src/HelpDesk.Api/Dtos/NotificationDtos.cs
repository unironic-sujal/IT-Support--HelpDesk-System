namespace HelpDesk.Api.Dtos;

/// <summary>Paging of the signed-in person's notifications.</summary>
public sealed class NotificationListQuery
{
    public int Page { get; set; } = 1;

    public int PageSize { get; set; } = 20;

    public bool UnreadOnly { get; set; }
}

public sealed record NotificationDto(
    long Id,
    string Type,
    string Title,
    string? Body,
    int? RequestId,
    string? Reference,
    string? RequestTitle,
    DateTimeOffset CreatedAt,
    bool IsRead);

public sealed record UnreadCountDto(int Count);

public sealed record MarkAllReadResultDto(int Marked);
