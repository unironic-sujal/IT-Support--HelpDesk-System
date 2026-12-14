using FluentValidation;
using HelpDesk.Api.Dtos;

namespace HelpDesk.Api.Validators;

public sealed class NotificationListQueryValidator : AbstractValidator<NotificationListQuery>
{
    private static readonly int[] AllowedPageSizes = [10, 20, 50];

    public NotificationListQueryValidator()
    {
        RuleFor(query => query.Page).GreaterThanOrEqualTo(1).WithMessage("Page must be 1 or higher.");
        RuleFor(query => query.PageSize).Must(size => AllowedPageSizes.Contains(size)).WithMessage("Page size must be 10, 20 or 50.");
    }
}
