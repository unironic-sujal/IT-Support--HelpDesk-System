using FluentValidation;
using HelpDesk.Api.Domain.Entities;
using HelpDesk.Api.Dtos;
using HelpDesk.Api.Services;

namespace HelpDesk.Api.Validators;

public sealed class AuditLogQueryValidator : AbstractValidator<AuditLogQuery>
{
    private static readonly int[] AllowedPageSizes = [10, 25, 50];

    public AuditLogQueryValidator()
    {
        RuleFor(query => query.Page).GreaterThanOrEqualTo(1).WithMessage("Page must be 1 or higher.");
        RuleFor(query => query.PageSize).Must(size => AllowedPageSizes.Contains(size)).WithMessage("Page size must be 10, 25 or 50.");
        RuleFor(query => query.Area!)
            .Must(area => AuditLogService.Areas.Contains(area))
            .WithMessage("Area must be users or catalog.")
            .When(query => !string.IsNullOrEmpty(query.Area));
        RuleFor(query => query.Action!)
            .Must(action => AuditActions.All.Contains(action))
            .WithMessage("That is not an audit action.")
            .When(query => !string.IsNullOrEmpty(query.Action));
        RuleFor(query => query.To)
            .GreaterThanOrEqualTo(query => query.From!.Value)
            .WithMessage("The end date must not be before the start date.")
            .When(query => query.From.HasValue && query.To.HasValue);
        RuleFor(query => query.Search).MaximumLength(100).WithMessage("Search text can be at most 100 characters.");
    }
}
