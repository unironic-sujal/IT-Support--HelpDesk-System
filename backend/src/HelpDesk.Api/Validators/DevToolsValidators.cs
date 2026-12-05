using FluentValidation;
using HelpDesk.Api.Dtos;

namespace HelpDesk.Api.Validators;

public sealed class TestEmailRequestValidator : AbstractValidator<TestEmailRequest>
{
    public TestEmailRequestValidator()
    {
        RuleFor(request => request.To).NotEmpty().EmailAddress();
    }
}

public sealed class AiTextRequestValidator : AbstractValidator<AiTextRequest>
{
    public AiTextRequestValidator()
    {
        RuleFor(request => request.Text).NotEmpty().MaximumLength(2000);
    }
}
