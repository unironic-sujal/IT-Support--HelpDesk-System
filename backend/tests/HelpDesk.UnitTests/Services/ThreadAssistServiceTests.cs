using HelpDesk.Api.Common.Errors;
using HelpDesk.Api.Domain.Constants;
using HelpDesk.Api.Domain.Enums;
using HelpDesk.Api.Dtos;
using HelpDesk.Api.Infrastructure.Ai;
using HelpDesk.Api.Services;
using Microsoft.EntityFrameworkCore;
using Moq;
using Xunit;
using static HelpDesk.UnitTests.Services.WorkflowTestHost;

namespace HelpDesk.UnitTests.Services;

public class ThreadAssistServiceTests
{
    private sealed class Rig(WorkflowTestHost host, Mock<IAiService> ai, Mock<IAiFeatures> features, ThreadAssistService sut)
    {
        public WorkflowTestHost Host { get; } = host;

        public Mock<IAiService> Ai { get; } = ai;

        public Mock<IAiFeatures> Features { get; } = features;

        public List<ThreadRequest> CatchUps { get; } = [];

        public List<ReplyDraftRequest> Drafts { get; } = [];

        public bool FromModel { get; set; } = true;

        public string Body { get; set; } = "Thanks for the details. Please restart the laptop and tell me what you see.";

        public IReadOnlyList<string> Lines { get; set; } = ["The requester cannot boot the laptop.", "Support asked for a restart.", "Waiting on the requester."];

        public Task<CatchUpDto> CatchUpAsync(int requestId, int actor = Sam, string role = Roles.Assignee) =>
            sut.CatchUpAsync(actor, role, requestId, CancellationToken.None);

        public Task<ReplyDraftAnswerDto> DraftAsync(int requestId, string? hint = null, int actor = Sam, string role = Roles.Assignee) =>
            sut.DraftReplyAsync(actor, role, requestId, hint, CancellationToken.None);
    }

    private static async Task<Rig> CreateAsync(bool featureOn = true)
    {
        var host = await WorkflowTestHost.CreateAsync();
        var ai = new Mock<IAiService>();
        var features = new Mock<IAiFeatures>();
        features.SetupGet(item => item.WorkbenchEnabled).Returns(featureOn);
        var sut = new ThreadAssistService(host.Db, ai.Object, features.Object, new AiInteractionLog(host.Db, host.Clock));
        var rig = new Rig(host, ai, features, sut);
        ai.Setup(item => item.CatchUpAsync(It.IsAny<ThreadRequest>(), It.IsAny<CancellationToken>()))
            .Callback((ThreadRequest request, CancellationToken _) => rig.CatchUps.Add(request))
            .ReturnsAsync(() => rig.FromModel
                ? new AiResult<IReadOnlyList<string>>(rig.Lines, false, "Gemini")
                : new AiResult<IReadOnlyList<string>>(rig.Lines, true, RuleBasedAiProvider.Name));
        ai.Setup(item => item.DraftReplyAsync(It.IsAny<ReplyDraftRequest>(), It.IsAny<CancellationToken>()))
            .Callback((ReplyDraftRequest request, CancellationToken _) => rig.Drafts.Add(request))
            .ReturnsAsync(() => rig.FromModel
                ? new AiResult<string>(rig.Body, false, "Gemini")
                : new AiResult<string>(rig.Body, true, RuleBasedAiProvider.Name));
        return rig;
    }

    private static async Task<int> RaiseAsync(Rig rig, string description = "It shows a black screen after the update.")
    {
        var created = await rig.Host.Requests.CreateAsync(
            Ravi,
            new CreateRequestDto("Laptop will not boot", description, 1, "LT-0042", DeviceType.Laptop, null),
            CancellationToken.None);
        var request = await rig.Host.Db.Requests.SingleAsync(item => item.Id == created.Id);
        request.AssigneeId = Sam;
        await rig.Host.Db.SaveChangesAsync();
        return created.Id;
    }

    private static async Task SayAsync(Rig rig, int id, int author, string role, string body, bool internalNote = false)
    {
        await rig.Host.Comments.AddAsync(author, role, id, new AddCommentDto(body, internalNote), CancellationToken.None);
        rig.Host.Clock.Advance(TimeSpan.FromMinutes(5));
    }

    [Fact]
    public async Task When_the_switch_is_off_neither_help_is_available()
    {
        var rig = await CreateAsync(featureOn: false);
        var id = await RaiseAsync(rig);
        await SayAsync(rig, id, Ravi, Roles.Requester, "Still broken.");

        await Assert.ThrowsAsync<NotFoundException>(() => rig.CatchUpAsync(id));
        await Assert.ThrowsAsync<NotFoundException>(() => rig.DraftAsync(id));
        rig.Ai.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task A_missing_request_and_one_outside_the_persons_view_are_not_found()
    {
        var rig = await CreateAsync();
        var id = await RaiseAsync(rig);

        await Assert.ThrowsAsync<NotFoundException>(() => rig.CatchUpAsync(id + 50));
        await Assert.ThrowsAsync<NotFoundException>(() => rig.CatchUpAsync(id, Neha));
        await Assert.ThrowsAsync<NotFoundException>(() => rig.DraftAsync(id, null, Neha));
        await Assert.ThrowsAsync<NotFoundException>(() => rig.CatchUpAsync(id, Priya, Roles.Requester));
        rig.Ai.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task The_requester_who_owns_the_request_may_use_neither_help()
    {
        var rig = await CreateAsync();
        var id = await RaiseAsync(rig);
        await SayAsync(rig, id, Ravi, Roles.Requester, "Still broken.");

        await Assert.ThrowsAsync<ForbiddenException>(() => rig.CatchUpAsync(id, Ravi, Roles.Requester));
        await Assert.ThrowsAsync<ForbiddenException>(() => rig.DraftAsync(id, null, Ravi, Roles.Requester));
        rig.Ai.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task A_catch_up_with_nothing_written_is_a_conflict()
    {
        var rig = await CreateAsync();
        var id = await RaiseAsync(rig);

        await Assert.ThrowsAsync<ConflictException>(() => rig.CatchUpAsync(id));
        rig.Ai.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task The_catch_up_gives_the_lines_the_count_and_where_they_came_from_and_counts_it_as_shown()
    {
        var rig = await CreateAsync();
        var id = await RaiseAsync(rig);
        await SayAsync(rig, id, Ravi, Roles.Requester, "Still broken.");
        await SayAsync(rig, id, Sam, Roles.Assignee, "Please restart it.");

        var result = await rig.CatchUpAsync(id);

        Assert.Equal(rig.Lines, result.Lines);
        Assert.Equal(2, result.MessageCount);
        Assert.Equal("ai", result.Source);
        Assert.Equal("AI summary", result.Label);
        var shown = await rig.Host.Db.AiInteractions.SingleAsync();
        Assert.Equal(result.InteractionId, shown.Id);
        Assert.Equal(AiInteractionKind.CatchUp, shown.Kind);
        Assert.Equal(Sam, shown.UserId);
        Assert.Equal(id, shown.RequestId);
        Assert.Equal(AiInteractionOutcome.Shown, shown.Outcome);
    }

    [Fact]
    public async Task Without_a_model_the_catch_up_and_the_draft_are_labelled_basic()
    {
        var rig = await CreateAsync();
        rig.FromModel = false;
        var id = await RaiseAsync(rig);
        await SayAsync(rig, id, Ravi, Roles.Requester, "Still broken.");

        var catchUp = await rig.CatchUpAsync(id);
        var draft = await rig.DraftAsync(id);

        Assert.Equal(("basic", "Basic summary"), (catchUp.Source, catchUp.Label));
        Assert.Equal(("basic", "Basic draft"), (draft.Source, draft.Label));
        Assert.All(await rig.Host.Db.AiInteractions.ToListAsync(), item => Assert.True(item.IsFallback));
    }

    [Fact]
    public async Task The_catch_up_marks_who_wrote_each_message_and_includes_internal_notes_for_staff()
    {
        var rig = await CreateAsync();
        var id = await RaiseAsync(rig);
        await SayAsync(rig, id, Ravi, Roles.Requester, "Still broken.");
        await SayAsync(rig, id, Sam, Roles.Assignee, "Please restart it.");
        await SayAsync(rig, id, Sam, Roles.Assignee, "Battery looks swollen.", internalNote: true);

        await rig.CatchUpAsync(id, Asha, Roles.Admin);

        var thread = Assert.Single(rig.CatchUps);
        Assert.Equal([ThreadVoice.Requester, ThreadVoice.Support, ThreadVoice.InternalNote], thread.Messages.Select(message => message.Voice));
        Assert.Equal(["Still broken.", "Please restart it.", "Battery looks swollen."], thread.Messages.Select(message => message.Text));
        Assert.Equal("2026-12-01 09:00", thread.Messages[0].When);
        Assert.Equal("Hardware", thread.SubCategory);
        Assert.Equal("New", thread.Status);
    }

    [Fact]
    public async Task Only_the_last_thirty_messages_are_sent_oldest_first()
    {
        var rig = await CreateAsync();
        var id = await RaiseAsync(rig);
        for (var number = 1; number <= 35; number++)
        {
            await SayAsync(rig, id, Ravi, Roles.Requester, $"Message {number}");
        }

        var result = await rig.CatchUpAsync(id);

        var sent = Assert.Single(rig.CatchUps).Messages;
        Assert.Equal(30, sent.Count);
        Assert.Equal("Message 6", sent[0].Text);
        Assert.Equal("Message 35", sent[^1].Text);
        Assert.Equal(30, result.MessageCount);
    }

    [Fact]
    public async Task What_a_model_gets_is_redacted_and_what_comes_back_is_restored()
    {
        var rig = await CreateAsync();
        var id = await RaiseAsync(rig, "Mail me on ravi@example.com. Sam Assignee has the laptop.");
        await SayAsync(rig, id, Ravi, Roles.Requester, "Call +44 7700 900123 please.");
        rig.Lines = ["Contact [EMAIL_1] about the laptop.", "Support is [NAME_1]."];

        var result = await rig.CatchUpAsync(id);

        var thread = Assert.Single(rig.CatchUps);
        Assert.Contains("[EMAIL_1]", thread.Description);
        Assert.DoesNotContain("ravi@example.com", thread.Description);
        Assert.Contains("[NAME_1]", thread.Description);
        Assert.DoesNotContain("900123", thread.Messages[0].Text);
        Assert.Equal(["Contact ravi@example.com about the laptop.", "Support is Sam Assignee."], result.Lines);
    }

    private static async Task HoldAsync(Rig rig, int id, HoldReason reason, string comment)
    {
        await rig.Host.Workflow.ChangeStatusAsync(Sam, Roles.Assignee, id, new ChangeStatusDto(RequestStatus.BlockedWaitingForApproval, reason, comment, null), CancellationToken.None);
        rig.Host.Clock.Advance(TimeSpan.FromMinutes(5));
    }

    [Fact]
    public async Task A_hold_for_information_waits_on_the_requester_until_they_answer_and_then_on_support()
    {
        var rig = await CreateAsync();
        var id = await RaiseAsync(rig);
        await rig.Host.StartAsync(id);
        await HoldAsync(rig, id, HoldReason.Information, "Which charger do you use?");
        await SayAsync(rig, id, Sam, Roles.Assignee, "Probably the charger.", internalNote: true);

        await rig.CatchUpAsync(id);
        await SayAsync(rig, id, Ravi, Roles.Requester, "The one from the office.");
        await rig.CatchUpAsync(id);
        await rig.DraftAsync(id);

        var asked = rig.CatchUps[0];
        Assert.Equal("Blocked / Waiting (for information from the requester)", asked.Status);
        Assert.Equal(ThreadMoment.AskedForInformation, asked.Facts!.Moment);
        Assert.StartsWith("the requester", asked.Facts.WaitingOn);
        Assert.Equal("asked for information when putting it on hold", asked.Messages[0].About);
        Assert.Equal((ThreadMoment.Answered, "support (the requester has answered)"), (rig.CatchUps[1].Facts!.Moment, rig.CatchUps[1].Facts!.WaitingOn));
        Assert.Equal(ThreadMoment.Answered, rig.Drafts[0].Thread.Facts!.Moment);
    }

    [Fact]
    public async Task A_hold_for_approval_names_the_approver_to_staff_only_and_a_third_party_is_said()
    {
        var rig = await CreateAsync();
        var id = await RaiseAsync(rig);
        await rig.Host.StartAsync(id);
        await HoldAsync(rig, id, HoldReason.Approval, "It needs a new battery.");

        await rig.CatchUpAsync(id);
        await rig.DraftAsync(id);

        var facts = rig.CatchUps[0].Facts!;
        Assert.Equal("Waiting for Approval", rig.CatchUps[0].Status);
        Assert.Equal(ThreadMoment.WaitingForApproval, facts.Moment);
        Assert.Equal("an approval from [NAME_1] (an Admin) since 2026-12-01 09:00", facts.WaitingOn);
        Assert.Equal("an approval by an Admin", rig.Drafts[0].Thread.Facts!.WaitingOn);

        var vpn = await rig.Host.RaiseVpnAsync();
        await rig.DraftAsync(vpn.Id, null, Asha, Roles.Admin);
        Assert.Equal("an approval by the requester's reporting manager", rig.Drafts[1].Thread.Facts!.WaitingOn);

        var parts = await RaiseAsync(rig);
        await rig.Host.StartAsync(parts);
        await HoldAsync(rig, parts, HoldReason.ThirdParty, "Waiting for the maker.");
        await rig.CatchUpAsync(parts);
        Assert.Equal("Blocked / Waiting (for a third party)", rig.CatchUps[1].Status);
        Assert.Equal("a third party", rig.CatchUps[1].Facts!.WaitingOn);
    }

    [Fact]
    public async Task A_resolved_request_waits_on_nobody_unless_the_requester_wrote_afterwards_and_a_reopened_one_says_so()
    {
        var rig = await CreateAsync();
        var id = await RaiseAsync(rig);
        await rig.Host.StartAsync(id);
        await rig.Host.ResolveAsync(id);
        rig.Host.Clock.Advance(TimeSpan.FromMinutes(5));

        await rig.CatchUpAsync(id);
        await SayAsync(rig, id, Ravi, Roles.Requester, "It is black again.");
        await rig.CatchUpAsync(id);
        await rig.Host.Workflow.ReopenAsync(Ravi, Roles.Requester, id, new ReopenRequestDto("Still broken.", null), CancellationToken.None);
        rig.Host.Clock.Advance(TimeSpan.FromMinutes(5));
        await rig.CatchUpAsync(id);
        await SayAsync(rig, id, Sam, Roles.Assignee, "I will look again.");
        await rig.CatchUpAsync(id);

        Assert.Equal(
            [ThreadMoment.Resolved, ThreadMoment.WroteAfterResolved, ThreadMoment.Reopened, ThreadMoment.InProgress],
            rig.CatchUps.Select(thread => thread.Facts!.Moment));
        Assert.StartsWith("nobody", rig.CatchUps[0].Facts!.WaitingOn);
        Assert.Equal(1, rig.CatchUps[2].Facts!.Reopened);
        Assert.Equal("why it was reopened", rig.CatchUps[2].Messages[^1].About);
    }

    [Fact]
    public async Task An_ask_to_reassign_is_told_to_staff_redacted_and_never_goes_with_a_draft()
    {
        var rig = await CreateAsync();
        var id = await RaiseAsync(rig);
        await SayAsync(rig, id, Ravi, Roles.Requester, "Still broken.");
        await rig.Host.ReassignAsks.AskAsync(Sam, Roles.Assignee, id, new ReassignAskDto("Neha Assignee knows this better.", null), CancellationToken.None);

        await rig.CatchUpAsync(id);
        await rig.DraftAsync(id);

        var reason = rig.CatchUps[0].Facts!.ReassignReason;
        Assert.Contains("knows this better", reason);
        Assert.DoesNotContain("Neha Assignee", reason);
        Assert.Null(rig.Drafts[0].Thread.Facts!.ReassignReason);
    }

    [Fact]
    public async Task A_request_nobody_holds_waits_on_an_admin()
    {
        var rig = await CreateAsync();
        var id = await rig.Host.RaiseHardwareAsync(null);
        await SayAsync(rig, id, Ravi, Roles.Requester, "Any news?");

        await rig.CatchUpAsync(id, Asha, Roles.Admin);

        Assert.StartsWith("an Admin", rig.CatchUps[0].Facts!.WaitingOn);
        Assert.Equal(ThreadMoment.RequesterWrote, rig.CatchUps[0].Facts!.Moment);
    }

    [Fact]
    public async Task The_draft_never_sees_an_internal_note_and_the_code_adds_the_greeting_and_the_sign_off()
    {
        var rig = await CreateAsync();
        var id = await RaiseAsync(rig);
        await SayAsync(rig, id, Ravi, Roles.Requester, "Still broken.");
        await SayAsync(rig, id, Sam, Roles.Assignee, "Battery looks swollen, do not tell them yet.", internalNote: true);
        await SayAsync(rig, id, Sam, Roles.Assignee, "Please restart it.");

        var draft = await rig.DraftAsync(id, "ask for a photo");

        var sent = Assert.Single(rig.Drafts);
        Assert.Equal(["Still broken.", "Please restart it."], sent.Thread.Messages.Select(message => message.Text));
        Assert.DoesNotContain(sent.Thread.Messages, message => message.Voice == ThreadVoice.InternalNote);
        Assert.Equal("ask for a photo", sent.Hint);
        Assert.Equal(
            "Hi Ravi,\n\nThanks for the details. Please restart the laptop and tell me what you see.\n\nThanks,\nSam",
            draft.Text);
        Assert.Equal(("ai", "AI draft"), (draft.Source, draft.Label));
        Assert.Equal(AiInteractionKind.ReplyDraft, (await rig.Host.Db.AiInteractions.SingleAsync()).Kind);
    }

    [Fact]
    public async Task The_draft_works_on_a_request_nobody_has_written_on_yet_and_the_hint_is_redacted()
    {
        var rig = await CreateAsync();
        var id = await RaiseAsync(rig);

        await rig.DraftAsync(id, "tell them Sam Assignee will call on 07700 900123");

        var sent = Assert.Single(rig.Drafts);
        Assert.Empty(sent.Thread.Messages);
        Assert.Contains("[NAME_1]", sent.Hint);
        Assert.DoesNotContain("Sam Assignee", sent.Hint);
        Assert.DoesNotContain("900123", sent.Hint);
    }

    [Fact]
    public async Task A_placeholder_in_the_draft_is_put_back_and_an_admin_signs_with_their_own_first_name()
    {
        var rig = await CreateAsync();
        var id = await RaiseAsync(rig, "Mail me on ravi@example.com.");
        rig.Body = "I will write to you on [EMAIL_1].";

        var draft = await rig.DraftAsync(id, null, Asha, Roles.Admin);

        Assert.Equal("Hi Ravi,\n\nI will write to you on ravi@example.com.\n\nThanks,\nAsha", draft.Text);
    }
}
