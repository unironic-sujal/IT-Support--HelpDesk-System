using FluentValidation;
using HelpDesk.Api.Domain.Enums;
using HelpDesk.Api.Dtos;

namespace HelpDesk.Api.Validators;

internal static class WorkflowRules
{
    public static IRuleBuilderOptions<T, string?> BeARowVersion<T>(this IRuleBuilder<T, string?> rule) =>
        rule.Must(value => value is null || IsBase64(value)).WithMessage("The request version is not valid. Reload the request.");

    private static bool IsBase64(string value)
    {
        Span<byte> buffer = stackalloc byte[64];
        return Convert.TryFromBase64String(value, buffer, out _);
    }
}

public sealed class ChangeStatusDtoValidator : AbstractValidator<ChangeStatusDto>
{
    public ChangeStatusDtoValidator()
    {
        RuleFor(dto => dto.ToStatus).IsInEnum().WithMessage("Choose a valid status.");

        RuleFor(dto => dto.HoldReason)
            .NotNull().When(dto => dto.ToStatus == RequestStatus.BlockedWaitingForApproval)
            .WithMessage("Choose why the request is on hold.");

        RuleFor(dto => dto.HoldReason)
            .Null().When(dto => dto.ToStatus != RequestStatus.BlockedWaitingForApproval)
            .WithMessage("A hold reason only goes with Blocked / Waiting.");

        RuleFor(dto => dto.HoldReason)
            .IsInEnum().When(dto => dto.HoldReason is not null)
            .WithMessage("Choose a valid hold reason.");

        RuleFor(dto => dto.Comment)
            .NotEmpty().When(dto => dto.ToStatus == RequestStatus.Resolved)
            .WithMessage("Describe how the request was resolved.");

        RuleFor(dto => dto.Comment)
            .NotEmpty().When(dto => dto.ToStatus == RequestStatus.BlockedWaitingForApproval && dto.HoldReason == HoldReason.Information)
            .WithMessage("Say what information you need.");

        RuleFor(dto => dto.Comment)
            .MaximumLength(2000).WithMessage("A comment can be at most 2,000 characters.");

        RuleFor(dto => dto.RowVersion).BeARowVersion();
    }
}

public sealed class ReopenRequestDtoValidator : AbstractValidator<ReopenRequestDto>
{
    public ReopenRequestDtoValidator()
    {
        RuleFor(dto => dto.Reason)
            .Cascade(CascadeMode.Stop)
            .NotEmpty().WithMessage("Say why you are reopening the request.")
            .MaximumLength(1000).WithMessage("The reason can be at most 1,000 characters.");

        RuleFor(dto => dto.RowVersion).BeARowVersion();
    }
}

public sealed class ChangePriorityDtoValidator : AbstractValidator<ChangePriorityDto>
{
    public ChangePriorityDtoValidator()
    {
        RuleFor(dto => dto.Priority).IsInEnum().WithMessage("Choose a valid priority.");

        RuleFor(dto => dto.Reason)
            .Cascade(CascadeMode.Stop)
            .NotEmpty().WithMessage("Give a reason for the change.")
            .MaximumLength(1000).WithMessage("The reason can be at most 1,000 characters.");

        RuleFor(dto => dto.SuggestionInteractionId).GreaterThan(0).When(dto => dto.SuggestionInteractionId is not null);
        RuleFor(dto => dto.RowVersion).BeARowVersion();
    }
}

public sealed class AssignRequestDtoValidator : AbstractValidator<AssignRequestDto>
{
    public AssignRequestDtoValidator()
    {
        RuleFor(dto => dto.AssigneeId).GreaterThan(0).WithMessage("Choose an Assignee.");
        RuleFor(dto => dto.SuggestionInteractionId).GreaterThan(0).When(dto => dto.SuggestionInteractionId is not null);
        RuleFor(dto => dto.RowVersion).BeARowVersion();
    }
}

public sealed class ReassignAskDtoValidator : AbstractValidator<ReassignAskDto>
{
    public ReassignAskDtoValidator()
    {
        RuleFor(dto => dto.Reason)
            .Cascade(CascadeMode.Stop)
            .NotEmpty().WithMessage("Give a reason.")
            .MaximumLength(1000).WithMessage("The reason can be at most 1,000 characters.");

        RuleFor(dto => dto.RowVersion).BeARowVersion();
    }
}

public sealed class WithdrawReassignAskDtoValidator : AbstractValidator<WithdrawReassignAskDto>
{
    public WithdrawReassignAskDtoValidator()
    {
        RuleFor(dto => dto.RowVersion).BeARowVersion();
    }
}

public sealed class AddCommentDtoValidator : AbstractValidator<AddCommentDto>
{
    public AddCommentDtoValidator()
    {
        RuleFor(dto => dto.Body)
            .Cascade(CascadeMode.Stop)
            .NotEmpty().WithMessage("Write a comment first.")
            .MaximumLength(2000).WithMessage("A comment can be at most 2,000 characters.");

        RuleFor(dto => dto.DraftInteractionId).GreaterThan(0).When(dto => dto.DraftInteractionId is not null);
    }
}

public sealed class ApproveRequestDtoValidator : AbstractValidator<ApproveRequestDto>
{
    public ApproveRequestDtoValidator()
    {
        RuleFor(dto => dto.Reason).MaximumLength(1000).WithMessage("The reason can be at most 1,000 characters.");
        RuleFor(dto => dto.RowVersion).BeARowVersion();
    }
}

public sealed class RejectRequestDtoValidator : AbstractValidator<RejectRequestDto>
{
    public RejectRequestDtoValidator()
    {
        RuleFor(dto => dto.Reason)
            .Cascade(CascadeMode.Stop)
            .NotEmpty().WithMessage("Say why you are rejecting the request.")
            .MaximumLength(1000).WithMessage("The reason can be at most 1,000 characters.");

        RuleFor(dto => dto.RowVersion).BeARowVersion();
    }
}

public sealed class RateRequestDtoValidator : AbstractValidator<RateRequestDto>
{
    public RateRequestDtoValidator()
    {
        RuleFor(dto => dto.Score).InclusiveBetween(1, 5).WithMessage("Choose a rating from 1 to 5 stars.");
        RuleFor(dto => dto.Comment).MaximumLength(500).WithMessage("The comment can be at most 500 characters.");
    }
}
