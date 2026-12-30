using FluentValidation;
using HelpDesk.Api.Dtos;

namespace HelpDesk.Api.Validators;

public sealed class RequestListQueryValidator : AbstractValidator<RequestListQuery>
{
    private static readonly int[] AllowedPageSizes = [10, 25, 50];

    public RequestListQueryValidator()
    {
        RuleFor(query => query.Page).GreaterThanOrEqualTo(1).WithMessage("Page must be 1 or higher.");
        RuleFor(query => query.PageSize)
            .Must(size => AllowedPageSizes.Contains(size))
            .WithMessage("Page size must be 10, 25 or 50.");
        RuleFor(query => query.Status!.Value).IsInEnum().WithMessage("Status is not valid.").When(query => query.Status.HasValue);
        RuleFor(query => query.Priority!.Value).IsInEnum().WithMessage("Priority is not valid.").When(query => query.Priority.HasValue);
        RuleFor(query => query.SubCategoryId!.Value).GreaterThan(0).WithMessage("Sub-category is not valid.").When(query => query.SubCategoryId.HasValue);
        RuleFor(query => query.Search).MaximumLength(100).WithMessage("Search text can be at most 100 characters.");
        RuleFor(query => query.Sort).IsInEnum().WithMessage("Sort column is not valid.");
        RuleFor(query => query.CreatedTo)
            .GreaterThanOrEqualTo(query => query.CreatedFrom!.Value)
            .WithMessage("The end date must not be before the start date.")
            .When(query => query.CreatedFrom.HasValue && query.CreatedTo.HasValue);
    }
}

/// <summary>The My Requests list has its own query type, so it needs its own validator: the shared rules are included here.</summary>
public sealed class MyRequestsQueryValidator : AbstractValidator<MyRequestsQuery>
{
    public MyRequestsQueryValidator() => Include(new RequestListQueryValidator());
}

public sealed class AssignedRequestsQueryValidator : AbstractValidator<AssignedRequestsQuery>
{
    public AssignedRequestsQueryValidator()
    {
        Include(new RequestListQueryValidator());
        RuleFor(query => query.View).IsInEnum().WithMessage("View is not valid.");
    }
}

public sealed class AllRequestsQueryValidator : AbstractValidator<AllRequestsQuery>
{
    public AllRequestsQueryValidator()
    {
        Include(new RequestListQueryValidator());
        RuleFor(query => query.View).IsInEnum().WithMessage("View is not valid.");
        RuleFor(query => query.AssigneeId!.Value).GreaterThan(0).WithMessage("Assignee is not valid.").When(query => query.AssigneeId.HasValue);
    }
}
