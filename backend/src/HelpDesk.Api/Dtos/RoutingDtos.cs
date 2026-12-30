namespace HelpDesk.Api.Dtos;

/// <summary>The Assignee routing screen (US-8.2): who can take what, who is available, and how busy each person is.</summary>
public sealed record RoutingDto(IReadOnlyList<RoutingAssigneeDto> Assignees, IReadOnlyList<RoutingSubCategoryDto> SubCategories);

public sealed record RoutingAssigneeDto(
    int Id,
    string FullName,
    string Email,
    string? Department,
    bool IsActive,
    bool IsAvailable,
    int OpenRequests,
    DateTimeOffset? LastAssignedAt,
    IReadOnlyList<int> SubCategoryIds);

public sealed record RoutingSubCategoryDto(int Id, string Name, bool RequiresApproval);

/// <summary>The new routing of the listed Assignees. An Assignee that is not listed is left as it is.</summary>
public sealed record SaveRoutingDto(IReadOnlyList<RoutingChangeDto> Assignees);

/// <summary>
/// What changes for one Assignee. A part that is left out (null) stays as it is, so marking someone unavailable cannot undo what another
/// Admin just did to their sub-categories. An empty list means that they handle nothing.
/// </summary>
public sealed record RoutingChangeDto(int Id, bool? IsAvailable = null, IReadOnlyList<int>? SubCategoryIds = null);
