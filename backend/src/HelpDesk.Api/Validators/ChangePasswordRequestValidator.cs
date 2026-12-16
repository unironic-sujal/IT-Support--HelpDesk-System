using FluentValidation;
using HelpDesk.Api.Dtos;

namespace HelpDesk.Api.Validators;

public sealed class ChangePasswordRequestValidator : AbstractValidator<ChangePasswordRequest>
{
    public ChangePasswordRequestValidator()
    {
        RuleFor(request => request.CurrentPassword)
            .Cascade(CascadeMode.Stop)
            .NotEmpty().WithMessage("Enter your current password.")
            .MaximumLength(128).WithMessage("Password is too long.");

        RuleFor(request => request.NewPassword).StrongPassword();

        RuleFor(request => request.NewPassword)
            .NotEqual(request => request.CurrentPassword)
            .WithMessage("Choose a password that is different from your current one.")
            .When(request => !string.IsNullOrEmpty(request.NewPassword) && !string.IsNullOrEmpty(request.CurrentPassword));
    }
}
