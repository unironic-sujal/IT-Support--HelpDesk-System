using FluentValidation;
using HelpDesk.Api.Data;
using HelpDesk.Api.Dtos;
using Microsoft.EntityFrameworkCore;

namespace HelpDesk.Api.Validators;

public sealed class CheckReasonDtoValidator : AbstractValidator<CheckReasonDto>
{
    public CheckReasonDtoValidator(AppDbContext db)
    {
        RuleFor(dto => dto.Reason)
            .Cascade(CascadeMode.Stop)
            .NotEmpty().WithMessage("Write your reason first.")
            .MaximumLength(500).WithMessage("The reason can be at most 500 characters.");

        RuleFor(dto => dto.SubCategoryId)
            .Cascade(CascadeMode.Stop)
            .GreaterThan(0).WithMessage("Choose a sub-category.")
            .MustAsync(async (id, cancellationToken) => await db.SubCategories
                .AsNoTracking()
                .AnyAsync(item => item.Id == id && item.IsActive && item.RequiresVpnDetails, cancellationToken))
            .WithMessage("Reasons can only be checked for a VPN request.");
    }
}

public sealed class IntakeDtoValidator : AbstractValidator<IntakeDto>
{
    public const int MaximumMessages = 20;
    public const int MaximumMessageLength = 1000;

    public IntakeDtoValidator()
    {
        RuleFor(dto => dto.Messages)
            .Cascade(CascadeMode.Stop)
            .NotNull().WithMessage("Write a message first.")
            .Must(messages => messages.Count > 0).WithMessage("Write a message first.")
            .Must(messages => messages.Count <= MaximumMessages).WithMessage($"A conversation can have at most {MaximumMessages} messages. Start over to begin a new one.")
            .Must(messages => messages[^1] is not null && string.Equals(messages[^1].Role, "user", StringComparison.OrdinalIgnoreCase))
            .WithMessage("The last message must be yours.");

        RuleForEach(dto => dto.Messages).ChildRules(message =>
        {
            message.RuleFor(item => item.Role)
                .Must(role => string.Equals(role, "user", StringComparison.OrdinalIgnoreCase) || string.Equals(role, "assistant", StringComparison.OrdinalIgnoreCase))
                .WithMessage("A message comes from the user or the assistant.");
            message.RuleFor(item => item.Text)
                .Cascade(CascadeMode.Stop)
                .Must(text => !string.IsNullOrWhiteSpace(text)).WithMessage("A message cannot be empty.")
                .Must(text => text.Length <= MaximumMessageLength).WithMessage($"A message can be at most {MaximumMessageLength:N0} characters.");
        }).When(dto => dto.Messages is not null);

        RuleFor(dto => dto.InteractionId)
            .GreaterThan(0).When(dto => dto.InteractionId.HasValue)
            .WithMessage("The interaction id is not valid.");
    }
}

public sealed class ReplyDraftDtoValidator : AbstractValidator<ReplyDraftDto>
{
    public const int MaximumHintLength = 300;

    public ReplyDraftDtoValidator()
    {
        RuleFor(dto => dto.Hint)
            .MaximumLength(MaximumHintLength).WithMessage($"What the reply should say can be at most {MaximumHintLength} characters.");
    }
}

public sealed class AssistantAskDtoValidator : AbstractValidator<AssistantAskDto>
{
    public const int MaximumMessages = 20;
    public const int MaximumQuestionLength = 1000;
    public const int MaximumAnswerLength = 2500;

    public AssistantAskDtoValidator()
    {
        RuleFor(dto => dto.Messages)
            .Cascade(CascadeMode.Stop)
            .NotNull().WithMessage("Write a question first.")
            .Must(messages => messages.Count > 0).WithMessage("Write a question first.")
            .Must(messages => messages.Count <= MaximumMessages).WithMessage($"A chat can have at most {MaximumMessages} messages. Start a new chat to go on.")
            .Must(messages => messages[^1] is { FromUser: true }).WithMessage("The last message must be yours.");

        RuleForEach(dto => dto.Messages).ChildRules(message =>
        {
            message.RuleFor(item => item.Text)
                .Cascade(CascadeMode.Stop)
                .Must(text => !string.IsNullOrWhiteSpace(text)).WithMessage("A message cannot be empty.");
            message.RuleFor(item => item)
                .Must(item => item.Text is null || item.Text.Length <= (item.FromUser ? MaximumQuestionLength : MaximumAnswerLength))
                .WithMessage($"A question can be at most {MaximumQuestionLength:N0} characters.");
        }).When(dto => dto.Messages is not null);

        RuleFor(dto => dto.UtcOffsetMinutes)
            .InclusiveBetween(-840, 840).WithMessage("The time zone is not valid.");
    }
}
