using FluentValidation;
using HelpDesk.Api.Dtos;

namespace HelpDesk.Api.Validators;

public sealed class ResetPasswordRequestValidator : AbstractValidator<ResetPasswordRequest>
{
    public ResetPasswordRequestValidator()
    {
        // A real token is 43 characters. Anything longer is not one and is not looked up.
        RuleFor(request => request.Token)
            .Cascade(CascadeMode.Stop)
            .NotEmpty().WithMessage("This link is not complete. Ask for a new one.")
            .MaximumLength(128).WithMessage("This link is not valid. Ask for a new one.");

        RuleFor(request => request.NewPassword).StrongPassword();
    }
}
