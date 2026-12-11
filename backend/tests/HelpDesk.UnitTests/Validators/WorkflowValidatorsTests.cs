using HelpDesk.Api.Domain.Enums;
using HelpDesk.Api.Dtos;
using HelpDesk.Api.Validators;
using Xunit;

namespace HelpDesk.UnitTests.Validators;

public class WorkflowValidatorsTests
{
    private readonly ChangeStatusDtoValidator status = new();

    [Fact]
    public void Blocked_needs_a_hold_reason()
    {
        var result = status.Validate(new ChangeStatusDto(RequestStatus.BlockedWaitingForApproval, null, null, null));

        Assert.Contains(result.Errors, error => error.PropertyName == "HoldReason");
    }

    [Fact]
    public void A_hold_reason_only_goes_with_blocked()
    {
        var result = status.Validate(new ChangeStatusDto(RequestStatus.InProgress, HoldReason.ThirdParty, null, null));

        Assert.Contains(result.Errors, error => error.PropertyName == "HoldReason");
    }

    [Fact]
    public void Resolved_needs_a_resolution_comment()
    {
        Assert.Contains(status.Validate(new ChangeStatusDto(RequestStatus.Resolved, null, "  ", null)).Errors, error => error.PropertyName == "Comment");
        Assert.True(status.Validate(new ChangeStatusDto(RequestStatus.Resolved, null, "Replaced the battery.", null)).IsValid);
    }

    [Fact]
    public void An_information_hold_needs_the_question_but_a_third_party_hold_does_not()
    {
        Assert.False(status.Validate(new ChangeStatusDto(RequestStatus.BlockedWaitingForApproval, HoldReason.Information, null, null)).IsValid);
        Assert.True(status.Validate(new ChangeStatusDto(RequestStatus.BlockedWaitingForApproval, HoldReason.Information, "Which model is it?", null)).IsValid);
        Assert.True(status.Validate(new ChangeStatusDto(RequestStatus.BlockedWaitingForApproval, HoldReason.ThirdParty, null, null)).IsValid);
    }

    [Fact]
    public void An_approval_hold_cannot_be_set_by_hand_yet()
    {
        var result = status.Validate(new ChangeStatusDto(RequestStatus.BlockedWaitingForApproval, HoldReason.Approval, null, null));

        Assert.Contains(result.Errors, error => error.PropertyName == "HoldReason");
    }

    [Fact]
    public void An_unknown_status_or_a_bad_row_version_is_refused()
    {
        Assert.False(status.Validate(new ChangeStatusDto((RequestStatus)9, null, null, null)).IsValid);
        Assert.False(status.Validate(new ChangeStatusDto(RequestStatus.InProgress, null, null, "not base64!!")).IsValid);
        Assert.True(status.Validate(new ChangeStatusDto(RequestStatus.InProgress, null, null, "AAAAAAAAB9E=")).IsValid);
    }

    [Fact]
    public void Reopen_and_priority_changes_need_a_reason()
    {
        Assert.False(new ReopenRequestDtoValidator().Validate(new ReopenRequestDto(" ", null)).IsValid);
        Assert.False(new ChangePriorityDtoValidator().Validate(new ChangePriorityDto(Priority.High, "", null)).IsValid);
        Assert.False(new ChangePriorityDtoValidator().Validate(new ChangePriorityDto((Priority)9, "Urgent", null)).IsValid);
        Assert.True(new ChangePriorityDtoValidator().Validate(new ChangePriorityDto(Priority.High, "Urgent", null)).IsValid);
    }

    [Fact]
    public void A_comment_must_be_one_to_2000_characters()
    {
        var validator = new AddCommentDtoValidator();

        Assert.False(validator.Validate(new AddCommentDto("   ", false)).IsValid);
        Assert.True(validator.Validate(new AddCommentDto(new string('a', 2000), false)).IsValid);
        Assert.False(validator.Validate(new AddCommentDto(new string('a', 2001), false)).IsValid);
    }
}
