using FluentValidation;
using HelpDesk.Api.Dtos;

namespace HelpDesk.Api.Validators;

public sealed class SaveRoutingDtoValidator : AbstractValidator<SaveRoutingDto>
{
    public SaveRoutingDtoValidator()
    {
        RuleFor(dto => dto.Assignees).NotNull().WithMessage("Send the Assignees to save.");
        RuleForEach(dto => dto.Assignees).ChildRules(change =>
        {
            change.RuleFor(item => item.Id).GreaterThan(0).WithMessage("Choose a valid Assignee.");
            change.RuleFor(item => item.SubCategoryIds).NotNull().WithMessage("Send the sub-categories of each Assignee.");
        });
    }
}
