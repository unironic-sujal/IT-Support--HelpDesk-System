namespace HelpDesk.Api.Domain.Entities;

public class AssigneeSubCategory
{
    public int AssigneeId { get; set; }

    public ApplicationUser? Assignee { get; set; }

    public int SubCategoryId { get; set; }

    public SubCategory? SubCategory { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}
