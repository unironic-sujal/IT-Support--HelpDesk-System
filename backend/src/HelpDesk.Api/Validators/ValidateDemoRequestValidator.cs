using FluentValidation;
using HelpDesk.Api.Dtos;

namespace HelpDesk.Api.Validators;

public sealed class ValidateDemoRequestValidator : AbstractValidator<ValidateDemoRequest>
{
    public ValidateDemoRequestValidator()
    {
        RuleFor(request => request.Name).NotEmpty().MaximumLength(100);
        RuleFor(request => request.Email).NotEmpty().EmailAddress();
    }
}
