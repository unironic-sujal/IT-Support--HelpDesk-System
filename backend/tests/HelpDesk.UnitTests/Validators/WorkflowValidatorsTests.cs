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
    public void An_approval_hold_is_a_valid_choice_for_an_assignee()
    {
        var result = status.Validate(new ChangeStatusDto(RequestStatus.BlockedWaitingForApproval, HoldReason.Approval, null, null));

        Assert.True(result.IsValid);
    }

    [Fact]
    public void A_rejection_needs_a_reason_and_an_approval_does_not()
    {
        Assert.False(new RejectRequestDtoValidator().Validate(new RejectRequestDto("", null)).IsValid);
        Assert.False(new RejectRequestDtoValidator().Validate(new RejectRequestDto("   ", null)).IsValid);
        Assert.False(new RejectRequestDtoValidator().Validate(new RejectRequestDto(new string('a', 1001), null)).IsValid);
        Assert.True(new RejectRequestDtoValidator().Validate(new RejectRequestDto("Not needed for this project.", null)).IsValid);
        Assert.True(new ApproveRequestDtoValidator().Validate(new ApproveRequestDto(null, null)).IsValid);
        Assert.False(new ApproveRequestDtoValidator().Validate(new ApproveRequestDto(new string('a', 1001), null)).IsValid);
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
    public void A_priority_change_that_followed_a_suggestion_carries_its_id()
    {
        var validator = new ChangePriorityDtoValidator();

        Assert.True(validator.Validate(new ChangePriorityDto(Priority.High, "Urgent", null, 12)).IsValid);
        Assert.Contains(validator.Validate(new ChangePriorityDto(Priority.High, "Urgent", null, 0)).Errors, error => error.PropertyName == "SuggestionInteractionId");
        Assert.Contains(validator.Validate(new ChangePriorityDto(Priority.High, "Urgent", null, -3)).Errors, error => error.PropertyName == "SuggestionInteractionId");
    }

    [Fact]
    public void A_comment_must_be_one_to_2000_characters()
    {
        var validator = new AddCommentDtoValidator();

        Assert.False(validator.Validate(new AddCommentDto("   ", false)).IsValid);
        Assert.True(validator.Validate(new AddCommentDto(new string('a', 2000), false)).IsValid);
        Assert.False(validator.Validate(new AddCommentDto(new string('a', 2001), false)).IsValid);
    }

    [Fact]
    public void A_reply_that_began_as_a_draft_carries_its_id()
    {
        var validator = new AddCommentDtoValidator();

        Assert.True(validator.Validate(new AddCommentDto("Hello", false, 12)).IsValid);
        Assert.Contains(validator.Validate(new AddCommentDto("Hello", false, 0)).Errors, error => error.PropertyName == "DraftInteractionId");
        Assert.Contains(validator.Validate(new AddCommentDto("Hello", false, -5)).Errors, error => error.PropertyName == "DraftInteractionId");
    }

    [Fact]
    public void A_note_for_the_draft_is_optional_and_at_most_300_characters()
    {
        var validator = new ReplyDraftDtoValidator();

        Assert.True(validator.Validate(new ReplyDraftDto(null)).IsValid);
        Assert.True(validator.Validate(new ReplyDraftDto(new string('a', 300))).IsValid);
        Assert.False(validator.Validate(new ReplyDraftDto(new string('a', 301))).IsValid);
    }
}
