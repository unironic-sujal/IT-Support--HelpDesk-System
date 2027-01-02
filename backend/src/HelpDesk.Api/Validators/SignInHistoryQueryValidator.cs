using FluentValidation;
using HelpDesk.Api.Dtos;
using HelpDesk.Api.Services;

namespace HelpDesk.Api.Validators;

public sealed class SignInHistoryQueryValidator : AbstractValidator<SignInHistoryQuery>
{
    private static readonly int[] AllowedPageSizes = [10, 25, 50];

    public SignInHistoryQueryValidator()
    {
        RuleFor(query => query.Page).GreaterThanOrEqualTo(1).WithMessage("Page must be 1 or higher.");
        RuleFor(query => query.PageSize).Must(size => AllowedPageSizes.Contains(size)).WithMessage("Page size must be 10, 25 or 50.");
        RuleFor(query => query.Result!)
            .Must(result => SignInHistoryService.Results.Contains(result))
            .WithMessage("That is not a sign-in result.")
            .When(query => !string.IsNullOrEmpty(query.Result));
        RuleFor(query => query.To)
            .GreaterThanOrEqualTo(query => query.From!.Value)
            .WithMessage("The end date must not be before the start date.")
            .When(query => query.From.HasValue && query.To.HasValue);
        RuleFor(query => query.Search).MaximumLength(100).WithMessage("Search text can be at most 100 characters.");
    }
}
