using System.Globalization;
using HelpDesk.Api.Common.Errors;
using HelpDesk.Api.Domain.Constants;
using HelpDesk.Api.Domain.Entities;
using HelpDesk.Api.Domain.Enums;
using HelpDesk.Api.Dtos;
using HelpDesk.Api.Infrastructure.Ai;
using HelpDesk.Api.Services;
using Microsoft.EntityFrameworkCore;
using Moq;
using Xunit;
using static HelpDesk.UnitTests.Services.WorkflowTestHost;

namespace HelpDesk.UnitTests.Services;

public class AssistantServiceTests
{
    private sealed class Rig(WorkflowTestHost host, Mock<IAiService> ai, Mock<IAiFeatures> features, AssistantService sut)
    {
        public WorkflowTestHost Host { get; } = host;

        public Mock<IAiService> Ai { get; } = ai;

        public Mock<IAiFeatures> Features { get; } = features;

        public List<AssistantRequest> Asked { get; } = [];

        /// <summary>What the "model" says. By default the basic rules answer, as when no model is set up.</summary>
        public Func<AssistantRequest, AiResult<AssistantTurn>> Respond { get; set; } = request => new(AssistantRules.Answer(request), true, RuleBasedAiProvider.Name);

        public static AiResult<AssistantTurn> Model(AssistantTurn turn) => new(turn, false, "Gemini");

        public Task<AssistantAnswerDto> AskAsync(string question, int actor = Sam, int offset = 0) =>
            sut.AskAsync(actor, new AssistantAskDto([new AssistantMessageDto(true, question)], offset), CancellationToken.None);

        public Task<AssistantAnswerDto> AskAsync(IReadOnlyList<AssistantMessageDto> messages, int actor = Sam) =>
            sut.AskAsync(actor, new AssistantAskDto(messages), CancellationToken.None);
    }

    private static async Task<Rig> CreateAsync(bool featureOn = true)
    {
        var host = await WorkflowTestHost.CreateAsync();
        var ai = new Mock<IAiService>();
        var features = new Mock<IAiFeatures>();
        features.SetupGet(item => item.AssistantEnabled).Returns(featureOn);
        var sut = new AssistantService(host.Db, ai.Object, features.Object, new AiInteractionLog(host.Db, host.Clock), host.Settings, host.Clock);
        var rig = new Rig(host, ai, features, sut);
        ai.Setup(item => item.AssistAsync(It.IsAny<AssistantRequest>(), It.IsAny<CancellationToken>()))
            .Callback((AssistantRequest request, CancellationToken _) => rig.Asked.Add(request))
            .ReturnsAsync((AssistantRequest request, CancellationToken _) => rig.Respond(request));
        return rig;
    }

    /// <summary>The in-memory database does not compute the reference, so the tests give each request one.</summary>
    private static async Task<int> WithReferenceAsync(Rig rig, int id, string reference)
    {
        var request = await rig.Host.Db.Requests.SingleAsync(item => item.Id == id);
        request.Reference = reference;
        await rig.Host.Db.SaveChangesAsync();
        return id;
    }

    private static async Task AssignedAtAsync(Rig rig, int id, DateTimeOffset when)
    {
        var request = await rig.Host.Db.Requests.SingleAsync(item => item.Id == id);
        request.AssignedAt = when;
        await rig.Host.Db.SaveChangesAsync();
    }

    private static Task CommentAsync(Rig rig, int id, int author, string role, string body, bool isInternal = false) =>
        rig.Host.Comments.AddAsync(author, role, id, new AddCommentDto(body, isInternal), CancellationToken.None);

    [Fact]
    public async Task The_assistant_is_not_available_when_it_is_switched_off_and_nothing_is_asked()
    {
        var rig = await CreateAsync(featureOn: false);

        await Assert.ThrowsAsync<NotFoundException>(() => rig.AskAsync("hello"));

        Assert.Empty(rig.Asked);
    }

    [Fact]
    public async Task Only_the_signed_in_assignees_own_requests_are_in_the_picture_open_ones_and_recently_resolved_ones_apart()
    {
        var rig = await CreateAsync();
        await rig.Host.RaiseHardwareAsync();
        var outage = await rig.Host.RaiseOutageAsync();
        await rig.Host.StartAsync(outage);
        var done = await rig.Host.RaiseHardwareAsync();
        await rig.Host.StartAsync(done);
        await rig.Host.ResolveAsync(done);
        await rig.Host.RaiseHardwareAsync(Neha);

        await rig.AskAsync("what do I have?");

        var workspace = rig.Asked.Single().Workspace;
        Assert.Equal(2, workspace.Open.Count);
        Assert.All(workspace.Open, ticket => Assert.True(ticket.IsOpen));
        Assert.Single(workspace.Resolved);
        Assert.Equal("Completed", workspace.Resolved[0].Outcome);
        Assert.Equal(3, workspace.Open.Concat(workspace.Resolved).Select(ticket => ticket.Handle).Distinct().Count());
    }

    [Fact]
    public async Task The_most_pressing_request_is_first_with_its_rank_and_reasons_and_the_counts_are_worked_out_by_the_code()
    {
        var rig = await CreateAsync();
        await rig.Host.RaiseHardwareAsync();
        var outage = await rig.Host.RaiseOutageAsync();
        await rig.Host.StartAsync(outage);
        rig.Host.Clock.Advance(TimeSpan.FromHours(9));

        await rig.AskAsync("what first?");

        var workspace = rig.Asked.Single().Workspace;
        var first = workspace.Open[0];
        Assert.Equal("Mail server is down", first.Title);
        Assert.Equal(1, first.Rank);
        Assert.Equal(SlaState.Overdue, first.Sla);
        Assert.Equal("overdue by 1h", first.DueText);
        Assert.Contains("Overdue by 1h", first.Reasons);
        Assert.Contains("Part of an outage", first.Reasons);
        Assert.Equal(2, workspace.Open[1].Rank);
        Assert.Equal(new AssistantCounts(2, 1, 1, 0, 0, 1, 0, 0, 0, 0), workspace.Counts);
    }

    [Fact]
    public async Task Nothing_the_model_reads_holds_a_reference_a_name_or_an_address()
    {
        var rig = await CreateAsync();
        var id = await WithReferenceAsync(rig, await rig.Host.RaiseHardwareAsync(), "IT-000101");
        await CommentAsync(rig, id, Ravi, Roles.Requester, "Ravi Requester here, write to ravi.r@example.com about LT-0042 please");
        await CommentAsync(rig, id, Sam, Roles.Assignee, "Asha Admin will approve", isInternal: true);

        await rig.AskAsync("what did Ravi Requester say on IT-000101? mail ravi.r@example.com");

        foreach (var request in rig.Asked)
        {
            var data = AiPrompt.Data(request);
            Assert.DoesNotContain("IT-000101", data);
            Assert.DoesNotContain("Ravi", data);
            Assert.DoesNotContain("Asha", data);
            Assert.DoesNotContain("ravi.r@example.com", data);
            Assert.DoesNotContain("LT-0042", data);
        }

        var asked = rig.Asked.Single();
        Assert.Equal("[REQ_1]", asked.Workspace.Open[0].Handle);
        Assert.StartsWith("[NAME_", asked.Workspace.Open[0].Requester);
        Assert.Contains("[REQ_1]", asked.Messages[^1].Text);
        Assert.Contains("[EMAIL_", asked.Messages[^1].Text);
    }

    [Fact]
    public async Task A_first_name_in_the_question_becomes_the_placeholder_of_the_requester_it_belongs_to()
    {
        var rig = await CreateAsync();
        await rig.Host.RaiseHardwareAsync();

        await rig.AskAsync("anything from ravi?");

        var asked = rig.Asked.Single();
        Assert.DoesNotContain("ravi", asked.Messages[^1].Text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(asked.Workspace.Open[0].Requester, asked.Messages[^1].Text);
    }

    [Fact]
    public async Task A_first_name_two_people_share_is_left_alone_because_it_would_be_a_guess()
    {
        var rig = await CreateAsync();
        await rig.Host.RaiseHardwareAsync();
        rig.Host.Db.Users.Add(new ApplicationUser { Id = 130, UserName = "ravi2", Email = "ravi2@helpdesk.local", FullName = "Ravi Rathod", CreatedAt = DateTimeOffset.UtcNow });
        await rig.Host.Db.SaveChangesAsync();
        var second = await rig.Host.RaiseHardwareAsync();
        var request = await rig.Host.Db.Requests.SingleAsync(item => item.Id == second);
        request.RequesterId = 130;
        await rig.Host.Db.SaveChangesAsync();

        await rig.AskAsync("anything from ravi?");

        Assert.Contains("ravi", rig.Asked.Single().Messages[^1].Text);
    }

    [Fact]
    public async Task The_answer_gets_its_real_references_names_and_addresses_back_and_the_cards_come_from_the_database()
    {
        var rig = await CreateAsync();
        var id = await WithReferenceAsync(rig, await rig.Host.RaiseHardwareAsync(), "IT-000101");
        await CommentAsync(rig, id, Ravi, Roles.Requester, "Please write to ravi.r@example.com");
        rig.Respond = _ => Rig.Model(Said(
            "Start with [REQ_1] (laptop). [NAME_1] wrote from [EMAIL_1].",
            "[REQ_1]"));

        var answer = await rig.AskAsync("what first?");

        Assert.Equal("Start with IT-000101 (laptop). Ravi Requester wrote from ravi.r@example.com.", answer.Text);
        Assert.True(answer.OnTopic);
        Assert.Equal("ai", answer.Source);
        Assert.Equal("AI answer", answer.Label);
        var card = Assert.Single(answer.Requests);
        Assert.Equal(new AssistantRequestCardDto(id, "IT-000101", "Laptop will not boot", "New", "Medium", "OnTrack", "on track, 1d left"), card);
    }

    [Fact]
    public async Task A_token_that_is_not_one_of_the_requests_given_never_reaches_the_screen_as_a_token()
    {
        var rig = await CreateAsync();
        await WithReferenceAsync(rig, await rig.Host.RaiseHardwareAsync(), "IT-000101");
        rig.Respond = _ => Rig.Model(Said("See [REQ_1] and [REQ_42].", "[REQ_42]"));

        var answer = await rig.AskAsync("hi");

        Assert.Equal("See IT-000101 and another request.", answer.Text);
        Assert.Single(answer.Requests);
    }

    [Fact]
    public async Task A_question_that_is_not_about_the_help_desk_gets_the_help_desks_own_refusal_and_no_cards()
    {
        var rig = await CreateAsync();
        await rig.Host.RaiseHardwareAsync();
        rig.Respond = _ => Rig.Model(new AssistantTurn(false, "Here is some code", ["[REQ_1]"], [], null));

        var answer = await rig.AskAsync("write me a fibonacci function");

        Assert.False(answer.OnTopic);
        Assert.Equal(AssistantService.OffTopicReply, answer.Text);
        Assert.Empty(answer.Requests);
    }

    [Fact]
    public async Task Without_a_model_the_basic_answer_is_given_and_labelled_as_basic()
    {
        var rig = await CreateAsync();
        await WithReferenceAsync(rig, await rig.Host.RaiseHardwareAsync(), "IT-000101");

        var answer = await rig.AskAsync("What needs my first attention?");

        Assert.Equal("basic", answer.Source);
        Assert.Equal("Basic answer", answer.Label);
        Assert.StartsWith("Start with these:", answer.Text);
        Assert.Contains("IT-000101 Laptop will not boot", answer.Text);
        Assert.Equal("IT-000101", Assert.Single(answer.Requests).Reference);
    }

    [Fact]
    public async Task The_model_may_ask_once_for_the_whole_conversation_of_a_request_it_was_given_and_nothing_else()
    {
        var rig = await CreateAsync();
        var id = await WithReferenceAsync(rig, await rig.Host.RaiseHardwareAsync(), "IT-000101");
        var other = await rig.Host.RaiseHardwareAsync(Neha);
        await CommentAsync(rig, id, Ravi, Roles.Requester, "It started after the update.");
        await CommentAsync(rig, other, Ravi, Roles.Requester, "Neha's secret thread.");
        rig.Respond = request => request.IsLastRound
            ? Rig.Model(Said("It started after the update.", "[REQ_1]"))
            : Rig.Model(new AssistantTurn(true, null, [], ["[REQ_1]", "[REQ_2]", "[REQ_77]"], null));

        var answer = await rig.AskAsync("why did it break?");

        Assert.Equal(2, rig.Asked.Count);
        Assert.False(rig.Asked[0].IsLastRound);
        Assert.True(rig.Asked[1].IsLastRound);
        var thread = Assert.Single(rig.Asked[1].Threads);
        Assert.Equal("[REQ_1]", thread.Handle);
        Assert.Contains(thread.Notes, note => note.Text == "It started after the update.");
        Assert.NotEmpty(thread.Events);
        Assert.DoesNotContain(rig.Asked[1].Threads.SelectMany(item => item.Notes), note => note.Text.Contains("secret"));
        Assert.Equal("It started after the update.", answer.Text);
    }

    [Fact]
    public async Task The_model_may_ask_for_older_resolved_requests_which_are_then_added_to_the_picture()
    {
        var rig = await CreateAsync();
        var old = await rig.Host.RaiseHardwareAsync();
        await rig.Host.StartAsync(old);
        await rig.Host.ResolveAsync(old);
        rig.Host.Clock.Advance(TimeSpan.FromDays(30));
        await rig.Host.RaiseOutageAsync();
        rig.Respond = request => request.IsLastRound
            ? Rig.Model(Said("One was resolved a month ago.", "[REQ_2]"))
            : Rig.Model(new AssistantTurn(true, null, [], [], 60));

        var answer = await rig.AskAsync("what did I resolve last month?");

        Assert.Empty(rig.Asked[0].Workspace.Resolved);
        Assert.Equal(14, rig.Asked[0].Workspace.ResolvedDays);
        Assert.Equal(60, rig.Asked[1].Workspace.ResolvedDays);
        Assert.Equal("Laptop will not boot", Assert.Single(rig.Asked[1].Workspace.Resolved).Title);
        Assert.Equal("Laptop will not boot", Assert.Single(answer.Requests).Title);
    }

    [Fact]
    public async Task A_reference_the_assignee_types_for_an_older_request_of_theirs_is_added_but_one_of_someone_elses_is_not()
    {
        var rig = await CreateAsync();
        var old = await WithReferenceAsync(rig, await rig.Host.RaiseHardwareAsync(), "IT-000102");
        await rig.Host.StartAsync(old);
        await rig.Host.ResolveAsync(old);
        rig.Host.Clock.Advance(TimeSpan.FromDays(40));
        await WithReferenceAsync(rig, await rig.Host.RaiseHardwareAsync(Neha), "IT-000103");
        await rig.Host.RaiseOutageAsync();

        await rig.AskAsync("what happened with IT-000102 and IT-000103?");

        var asked = rig.Asked.Single();
        var added = Assert.Single(asked.Workspace.Resolved);
        Assert.Equal("Laptop will not boot", added.Title);
        Assert.Contains(added.Handle, asked.Messages[^1].Text);
        Assert.DoesNotContain("IT-000103", asked.Messages[^1].Text);
        Assert.Contains("[ASSET_", asked.Messages[^1].Text);
        Assert.Single(asked.Workspace.Open);
    }

    [Fact]
    public async Task A_message_the_requester_wrote_last_is_new_and_waiting_until_the_assignee_writes()
    {
        var rig = await CreateAsync();
        var id = await rig.Host.RaiseHardwareAsync();
        await CommentAsync(rig, id, Ravi, Roles.Requester, "First message");
        rig.Host.Clock.Advance(TimeSpan.FromMinutes(10));
        await CommentAsync(rig, id, Sam, Roles.Assignee, "Please restart");
        rig.Host.Clock.Advance(TimeSpan.FromMinutes(10));
        await CommentAsync(rig, id, Ravi, Roles.Requester, "Restarted, still black");
        rig.Host.Clock.Advance(TimeSpan.FromHours(3));

        await rig.AskAsync("any new messages?");
        var waiting = rig.Asked[0].Workspace.Open[0];

        Assert.True(waiting.WaitingForMyReply);
        Assert.Equal(1, rig.Asked[0].Workspace.Counts.WaitingForMyReply);
        Assert.Equal(2, rig.Asked[0].Workspace.Counts.NewMessagesToday);
        Assert.Equal([false, false, true], waiting.Notes.Select(note => note.IsNew));
        Assert.Equal([ThreadVoice.Requester, ThreadVoice.Support, ThreadVoice.Requester], waiting.Notes.Select(note => note.Voice));
        Assert.Contains(waiting.Reasons, reason => reason.StartsWith("The requester wrote last and has been waiting 3h", StringComparison.Ordinal));

        await CommentAsync(rig, id, Sam, Roles.Assignee, "Try the charger");
        await rig.AskAsync("any new messages?");

        Assert.False(rig.Asked[1].Workspace.Open[0].WaitingForMyReply);
        Assert.DoesNotContain(rig.Asked[1].Workspace.Open[0].Notes, note => note.IsNew);
    }

    [Fact]
    public async Task An_internal_note_is_marked_as_one_and_never_counts_as_the_requester_waiting()
    {
        var rig = await CreateAsync();
        var id = await rig.Host.RaiseHardwareAsync();
        await CommentAsync(rig, id, Sam, Roles.Assignee, "Check the warranty", isInternal: true);

        await rig.AskAsync("hi");

        var ticket = rig.Asked.Single().Workspace.Open[0];
        Assert.False(ticket.WaitingForMyReply);
        Assert.Equal(ThreadVoice.InternalNote, Assert.Single(ticket.Notes).Voice);
    }

    private static Task HoldAsync(Rig rig, int id, HoldReason reason, string message) =>
        rig.Host.Workflow.ChangeStatusAsync(Sam, Roles.Assignee, id, new ChangeStatusDto(RequestStatus.BlockedWaitingForApproval, reason, message, null), CancellationToken.None);

    [Fact]
    public async Task An_internal_note_after_the_requesters_message_does_not_end_the_wait_for_a_reply()
    {
        var rig = await CreateAsync();
        var id = await rig.Host.RaiseHardwareAsync();
        await CommentAsync(rig, id, Ravi, Roles.Requester, "Any news?");
        rig.Host.Clock.Advance(TimeSpan.FromMinutes(5));
        await CommentAsync(rig, id, Sam, Roles.Assignee, "Check the warranty", isInternal: true);

        await rig.AskAsync("who waits for me?");

        Assert.True(rig.Asked.Single().Workspace.Open[0].WaitingForMyReply);
    }

    [Fact]
    public async Task A_question_asked_with_a_hold_waits_on_the_requester_until_they_answer_and_then_on_the_assignee()
    {
        var rig = await CreateAsync();
        var id = await rig.Host.RaiseHardwareAsync();
        await rig.Host.StartAsync(id);
        await HoldAsync(rig, id, HoldReason.Information, "Which laptop model is it?");

        await rig.AskAsync("what is on hold?");
        rig.Host.Clock.Advance(TimeSpan.FromMinutes(5));
        await CommentAsync(rig, id, Ravi, Roles.Requester, "A Latitude 5440");
        rig.Host.Clock.Advance(TimeSpan.FromHours(2));
        await rig.AskAsync("has anyone answered?");

        var before = rig.Asked[0].Workspace;
        Assert.Equal("information from the requester", before.Open[0].WaitingOn);
        Assert.False(before.Open[0].HoldAnswered);
        Assert.Equal((0, 1), (before.Counts.HoldsAnswered, before.Counts.HoldsWaitingForRequester));
        Assert.Equal("asked for information when putting it on hold", Assert.Single(before.Open[0].Notes).About);

        var after = rig.Asked[1].Workspace;
        Assert.Equal("the Assignee, to read the requester's answer and resume work", after.Open[0].WaitingOn);
        Assert.True(after.Open[0].HoldAnswered);
        Assert.Equal((1, 0), (after.Counts.HoldsAnswered, after.Counts.HoldsWaitingForRequester));
        Assert.Contains("The requester answered your question 2h ago, so work can resume", after.Open[0].Reasons);
        Assert.Equal(1, await rig.Host.Db.Requests.Where(RequesterReplies.HasReplied(rig.Host.Db)).CountAsync());
    }

    [Fact]
    public async Task A_hold_for_a_third_party_is_counted_apart()
    {
        var rig = await CreateAsync();
        var id = await rig.Host.RaiseHardwareAsync();
        await rig.Host.StartAsync(id);
        await HoldAsync(rig, id, HoldReason.ThirdParty, "Waiting for Dell");

        await rig.AskAsync("what is on hold?");

        var workspace = rig.Asked.Single().Workspace;
        Assert.Equal("a third party", workspace.Open[0].WaitingOn);
        Assert.Equal((1, 1, 0), (workspace.Counts.OtherHolds, workspace.Counts.HoldsForThirdParty, workspace.Counts.HoldsWaitingForRequester));
    }

    [Fact]
    public async Task A_pending_ask_to_reassign_is_shown_with_its_reason_redacted_and_is_gone_once_taken_back()
    {
        var rig = await CreateAsync();
        var id = await rig.Host.RaiseHardwareAsync();
        await rig.Host.ReassignAsks.AskAsync(Sam, Roles.Assignee, id, new ReassignAskDto("Neha Assignee knows this one, mail neha@example.com", null), CancellationToken.None);

        await rig.AskAsync("what did I ask to reassign?");
        await rig.Host.ReassignAsks.WithdrawAsync(Sam, Roles.Assignee, id, new WithdrawReassignAskDto(null), CancellationToken.None);
        await rig.AskAsync("what did I ask to reassign?");

        var asked = rig.Asked[0].Workspace;
        Assert.Equal(1, asked.Counts.ReassignAsked);
        Assert.Equal("2026-12-01 09:00", asked.Open[0].Reassign!.Since);
        Assert.Contains("knows this one", asked.Open[0].Reassign!.Reason);
        Assert.DoesNotContain("Neha", AiPrompt.Data(rig.Asked[0]));
        Assert.DoesNotContain("neha@example.com", AiPrompt.Data(rig.Asked[0]));

        Assert.Equal(0, rig.Asked[1].Workspace.Counts.ReassignAsked);
        Assert.Null(rig.Asked[1].Workspace.Open[0].Reassign);
    }

    [Fact]
    public async Task The_picture_says_whether_new_requests_come_to_this_assignee_and_for_which_active_sub_categories()
    {
        var rig = await CreateAsync();
        var linked = await rig.Host.Db.SubCategories.OrderBy(item => item.SortOrder).Take(2).ToListAsync();
        linked[1].IsActive = false;
        rig.Host.Db.AssigneeSubCategories.RemoveRange(rig.Host.Db.AssigneeSubCategories.Where(link => link.AssigneeId == Sam));
        rig.Host.Db.AssigneeSubCategories.AddRange(linked.Select(item => new AssigneeSubCategory { AssigneeId = Sam, SubCategoryId = item.Id }));
        await rig.Host.Db.SaveChangesAsync();

        await rig.AskAsync("am I available?");
        var sam = await rig.Host.Db.Users.SingleAsync(user => user.Id == Sam);
        sam.IsAvailable = false;
        await rig.Host.Db.SaveChangesAsync();
        var answer = await rig.AskAsync("am I available?");

        Assert.Equal([linked[0].Name], rig.Asked[0].Workspace.Self!.SubCategories);
        Assert.True(rig.Asked[0].Workspace.Self!.GetsNewRequests);
        Assert.False(rig.Asked[1].Workspace.Self!.GetsNewRequests);
        Assert.StartsWith("You are marked as not available", answer.Text);
    }

    [Fact]
    public async Task A_request_on_hold_for_an_approval_says_who_it_waits_on_without_naming_them_to_the_model()
    {
        var rig = await CreateAsync();
        var id = await rig.Host.RaiseHardwareAsync();
        var request = await rig.Host.Db.Requests.SingleAsync(item => item.Id == id);
        request.Status = RequestStatus.BlockedWaitingForApproval;
        request.HoldReason = HoldReason.Approval;
        rig.Host.Db.RequestApprovals.Add(new RequestApproval
        {
            RequestId = id,
            Kind = ApprovalKind.AssigneeHold,
            ApproverId = Asha,
            ApproverType = ApproverType.Admin,
            RequestedAt = rig.Host.Clock.GetUtcNow().AddDays(-1),
            Decision = ApprovalDecision.Pending,
        });
        await rig.Host.Db.SaveChangesAsync();

        await rig.AskAsync("what is waiting for approval?");

        var ticket = rig.Asked.Single().Workspace.Open[0];
        Assert.Equal("Waiting for Approval", ticket.Status);
        Assert.Equal(SlaState.Paused, ticket.Sla);
        Assert.Matches(@"^an approval from \[NAME_\d+\] \(an Admin\) since 2026-11-30 09:00$", ticket.WaitingOn);
        Assert.Equal(1, rig.Asked.Single().Workspace.Counts.WaitingForApproval);
    }

    [Fact]
    public async Task Today_means_the_assignees_own_day_so_the_time_zone_decides_what_was_assigned_today()
    {
        var rig = await CreateAsync();
        var id = await rig.Host.RaiseHardwareAsync();
        await AssignedAtAsync(rig, id, new DateTimeOffset(2026, 11, 30, 20, 0, 0, TimeSpan.Zero));

        await rig.AskAsync("assigned today?", offset: 0);
        await rig.AskAsync("assigned today?", offset: 600);
        await rig.AskAsync("assigned today?", offset: 330);
        await rig.AskAsync("assigned today?", offset: -300);

        Assert.False(rig.Asked[0].Workspace.Open[0].AssignedToday);
        Assert.Equal(0, rig.Asked[0].Workspace.Counts.AssignedToday);
        Assert.True(rig.Asked[1].Workspace.Open[0].AssignedToday);
        Assert.Equal(1, rig.Asked[1].Workspace.Counts.AssignedToday);
        Assert.True(rig.Asked[2].Workspace.Open[0].AssignedToday);
        Assert.False(rig.Asked[3].Workspace.Open[0].AssignedToday);
        Assert.Contains("UTC-05:00", rig.Asked[3].Workspace.TimeNote);
        Assert.Contains("UTC+10:00", rig.Asked[1].Workspace.TimeNote);
        Assert.Contains("UTC+05:30", rig.Asked[2].Workspace.TimeNote);
        Assert.Equal("2026-12-01 19:00", rig.Asked[1].Workspace.Now);
        Assert.Equal(new DateTime(2026, 12, 1).ToString("dddd d MMMM yyyy", CultureInfo.InvariantCulture), rig.Asked[0].Workspace.Today);
    }

    [Fact]
    public async Task A_time_zone_far_outside_the_real_range_is_held_to_it()
    {
        var rig = await CreateAsync();
        await rig.Host.RaiseHardwareAsync();

        await rig.AskAsync("hi", offset: 5000);

        Assert.Contains("UTC+14:00", rig.Asked.Single().Workspace.TimeNote);
    }

    [Fact]
    public async Task In_a_very_long_queue_an_answered_hold_is_still_given_although_it_ranks_past_the_cut_off()
    {
        var rig = await CreateAsync();
        var id = await rig.Host.RaiseHardwareAsync();
        await rig.Host.StartAsync(id);
        await HoldAsync(rig, id, HoldReason.Information, "Which laptop model is it?");
        rig.Host.Clock.Advance(TimeSpan.FromMinutes(5));
        await CommentAsync(rig, id, Ravi, Roles.Requester, "A Latitude 5440");
        await AddBulkAsync(rig, AssistantService.MostOpenShown + 2, Priority.Critical);

        await rig.AskAsync("has anyone answered?");

        var workspace = rig.Asked.Single().Workspace;
        var answered = Assert.Single(workspace.Open, ticket => ticket.HoldAnswered);
        Assert.True(answered.Rank > AssistantService.MostOpenShown);
        Assert.Equal(2, workspace.OpenNotShown);
    }

    private static async Task AddBulkAsync(Rig rig, int count, Priority priority = Priority.Medium)
    {
        for (var index = 0; index < count; index++)
        {
            rig.Host.Db.Requests.Add(new Request
            {
                RequestNumber = 5000 + index,
                Reference = $"IT-{5000 + index:D6}",
                Title = $"Bulk request {index}",
                Description = "Bulk",
                SubCategoryId = 1,
                RequesterId = Ravi,
                AssigneeId = Sam,
                Priority = priority,
                Status = RequestStatus.New,
                SlaTargetMinutes = 1440,
                CreatedAt = rig.Host.Clock.GetUtcNow(),
                UpdatedAt = rig.Host.Clock.GetUtcNow(),
            });
        }

        await rig.Host.Db.SaveChangesAsync();
    }

    [Fact]
    public async Task A_very_long_queue_lists_the_sixty_most_pressing_and_counts_the_rest()
    {
        var rig = await CreateAsync();
        await AddBulkAsync(rig, AssistantService.MostOpenShown + 2);

        await rig.AskAsync("how many?");

        var workspace = rig.Asked.Single().Workspace;
        Assert.Equal(AssistantService.MostOpenShown, workspace.Open.Count);
        Assert.Equal(2, workspace.OpenNotShown);
        Assert.Equal(AssistantService.MostOpenShown + 2, workspace.Counts.Open);
    }

    [Fact]
    public async Task A_resolved_request_carries_its_rating_and_the_requesters_feedback()
    {
        var rig = await CreateAsync();
        var id = await rig.Host.RaiseHardwareAsync();
        await rig.Host.StartAsync(id);
        await rig.Host.ResolveAsync(id);
        await rig.Host.Ratings.RateAsync(Ravi, Roles.Requester, id, new RateRequestDto(2, "Took too long, call me on +91 98765 43210"), CancellationToken.None);

        await rig.AskAsync("any low ratings?");

        var ticket = Assert.Single(rig.Asked.Single().Workspace.Resolved);
        Assert.Equal(2, ticket.Rating);
        Assert.Contains("Took too long", ticket.Feedback);
        Assert.DoesNotContain("98765", ticket.Feedback);
        Assert.All(ticket.Notes, note => Assert.False(note.IsNew));
    }

    [Fact]
    public async Task Each_answer_is_counted_without_the_question_or_the_answer()
    {
        var rig = await CreateAsync();
        await rig.Host.RaiseHardwareAsync();

        await rig.AskAsync("a private question");

        var row = await rig.Host.Db.AiInteractions.SingleAsync();
        Assert.Equal(AiInteractionKind.Assistant, row.Kind);
        Assert.Equal(Sam, row.UserId);
        Assert.True(row.IsFallback);
        Assert.Null(row.RequestId);
        Assert.Equal(AiInteractionOutcome.Shown, row.Outcome);
    }

    [Fact]
    public async Task The_chat_so_far_is_given_to_the_model_with_the_question_last_and_old_references_turned_into_tokens()
    {
        var rig = await CreateAsync();
        await WithReferenceAsync(rig, await rig.Host.RaiseHardwareAsync(), "IT-000101");

        await rig.AskAsync(
        [
            new AssistantMessageDto(true, "what first?"),
            new AssistantMessageDto(false, "Start with IT-000101 (Laptop will not boot)."),
            new AssistantMessageDto(true, "and why is it first?"),
        ]);

        var messages = rig.Asked.Single().Messages;
        Assert.Equal([true, false, true], messages.Select(message => message.FromUser));
        Assert.Equal("Start with [REQ_1] (Laptop will not boot).", messages[1].Text);
        Assert.Equal("and why is it first?", messages[2].Text);
    }

    [Fact]
    public async Task A_second_assignee_sees_only_their_own_picture()
    {
        var rig = await CreateAsync();
        await rig.Host.RaiseHardwareAsync();
        await rig.Host.RaiseOutageAsync(Neha);

        await rig.AskAsync("hi", actor: Neha);

        var workspace = rig.Asked.Single().Workspace;
        Assert.Equal("Mail server is down", Assert.Single(workspace.Open).Title);
    }

    private static AssistantTurn Said(string text, params string[] references) => new(true, text, references, [], null);
}
