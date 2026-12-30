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

public class RequesterAssistantServiceTests
{
    private sealed class Rig(WorkflowTestHost host, Mock<IAiFeatures> features, RequesterAssistantService sut)
    {
        public WorkflowTestHost Host { get; } = host;

        public Mock<IAiFeatures> Features { get; } = features;

        public List<RequesterAssistRequest> Asked { get; } = [];

        /// <summary>What the "model" says. By default the basic rules answer, as when no model is set up.</summary>
        public Func<RequesterAssistRequest, AiResult<AssistantTurn>> Respond { get; set; } = request => new(RequesterAssistantRules.Answer(request), true, RuleBasedAiProvider.Name);

        public static AiResult<AssistantTurn> Model(AssistantTurn turn) => new(turn, false, "Gemini");

        public Task<AssistantAnswerDto> AskAsync(string question, int actor = Ravi, int offset = 0) =>
            sut.AskAsync(actor, new AssistantAskDto([new AssistantMessageDto(true, question)], offset), CancellationToken.None);
    }

    private static async Task<Rig> CreateAsync(bool featureOn = true)
    {
        var host = await WorkflowTestHost.CreateAsync();
        var ai = new Mock<IAiService>();
        var features = new Mock<IAiFeatures>();
        features.SetupGet(item => item.RequesterAssistantEnabled).Returns(featureOn);
        var sut = new RequesterAssistantService(host.Db, ai.Object, features.Object, new AiInteractionLog(host.Db, host.Clock), host.Settings, host.Clock);
        var rig = new Rig(host, features, sut);
        ai.Setup(item => item.AssistRequesterAsync(It.IsAny<RequesterAssistRequest>(), It.IsAny<CancellationToken>()))
            .Callback((RequesterAssistRequest request, CancellationToken _) => rig.Asked.Add(request))
            .ReturnsAsync((RequesterAssistRequest request, CancellationToken _) => rig.Respond(request));
        return rig;
    }

    private static async Task WithReferenceAsync(Rig rig, int id, string reference)
    {
        var request = await rig.Host.Db.Requests.SingleAsync(item => item.Id == id);
        request.Reference = reference;
        await rig.Host.Db.SaveChangesAsync();
    }

    private static Task CommentAsync(Rig rig, int id, int author, string role, string body, bool isInternal = false) =>
        rig.Host.Comments.AddAsync(author, role, id, new AddCommentDto(body, isInternal), CancellationToken.None);

    private static Task HoldForInformationAsync(Rig rig, int id) =>
        rig.Host.Workflow.ChangeStatusAsync(Sam, Roles.Assignee, id, new ChangeStatusDto(RequestStatus.BlockedWaitingForApproval, HoldReason.Information, "Please send the asset tag.", null), CancellationToken.None);

    private static AssistantTurn Said(string text, params string[] references) => new(true, text, references, [], null);

    [Fact]
    public async Task The_assistant_is_not_available_when_it_is_switched_off_and_nothing_is_asked()
    {
        var rig = await CreateAsync(featureOn: false);

        await Assert.ThrowsAsync<NotFoundException>(() => rig.AskAsync("hello"));

        Assert.Empty(rig.Asked);
    }

    [Fact]
    public async Task Only_the_signed_in_requesters_own_requests_are_in_the_picture()
    {
        var rig = await CreateAsync();
        await rig.Host.RaiseHardwareAsync();
        var done = await rig.Host.RaiseHardwareAsync();
        await rig.Host.StartAsync(done);
        await rig.Host.ResolveAsync(done);
        var others = await rig.Host.RaiseHardwareAsync();
        var request = await rig.Host.Db.Requests.SingleAsync(item => item.Id == others);
        request.RequesterId = Priya;
        await rig.Host.Db.SaveChangesAsync();

        await rig.AskAsync("what is going on?");

        var workspace = rig.Asked.Single().Workspace;
        Assert.Single(workspace.Open);
        Assert.Single(workspace.Resolved);
        Assert.Equal(2, rig.Asked.Single().Tickets.Select(ticket => ticket.Handle).Distinct().Count());
        Assert.Empty(workspace.ToDecide);
    }

    [Fact]
    public async Task An_internal_note_of_the_support_team_never_reaches_the_model_or_the_answer()
    {
        var rig = await CreateAsync();
        var id = await rig.Host.RaiseHardwareAsync();
        await CommentAsync(rig, id, Ravi, Roles.Requester, "It still does not start.");
        await CommentAsync(rig, id, Sam, Roles.Assignee, "ZEBRA-4471 the board is probably dead", isInternal: true);
        await CommentAsync(rig, id, Sam, Roles.Assignee, "Please try another charger.");

        var answer = await rig.AskAsync("has support replied?");

        var data = AiPrompt.RequesterData(rig.Asked.Single());
        Assert.DoesNotContain("ZEBRA", data);
        Assert.DoesNotContain("ZEBRA", answer.Text);
        Assert.Contains("another charger", data);
        Assert.Equal(2, rig.Asked.Single().Workspace.Open[0].Notes.Count);
    }

    [Fact]
    public async Task Once_the_requester_has_answered_support_is_no_longer_waiting_for_them()
    {
        var rig = await CreateAsync();
        var id = await rig.Host.RaiseHardwareAsync();
        await rig.Host.StartAsync(id);
        await HoldForInformationAsync(rig, id);
        rig.Host.Clock.Advance(TimeSpan.FromHours(1));
        await CommentAsync(rig, id, Ravi, Roles.Requester, "It is LT-0042.");

        await rig.AskAsync("what do I need to do?");

        var workspace = rig.Asked.Single().Workspace;
        Assert.False(workspace.Open[0].NeedsMe);
        Assert.Equal("support to read your answer", workspace.Open[0].WaitingOn);
        Assert.Empty(workspace.Open[0].Reasons);
        Assert.Equal(0, workspace.Counts.WaitingForMe);
        Assert.Equal(1, workspace.Counts.OtherHolds);
    }

    [Fact]
    public async Task What_needs_the_requester_comes_first_with_its_reason_and_the_counts_are_worked_out_by_the_code()
    {
        var rig = await CreateAsync();
        var quiet = await rig.Host.RaiseHardwareAsync();
        await rig.Host.StartAsync(quiet);
        var asked = await rig.Host.RaiseOutageAsync();
        await rig.Host.StartAsync(asked);
        await HoldForInformationAsync(rig, asked);
        rig.Host.Clock.Advance(TimeSpan.FromHours(3));

        await rig.AskAsync("what do I need to do?");

        var workspace = rig.Asked.Single().Workspace;
        Assert.Equal("Mail server is down", workspace.Open[0].Title);
        Assert.True(workspace.Open[0].NeedsMe);
        Assert.Equal(1, workspace.Open[0].Rank);
        Assert.Contains(workspace.Open[0].Reasons, reason => reason.StartsWith("Support is waiting for your information", StringComparison.Ordinal));
        Assert.Equal(2, workspace.Open[1].Rank);
        Assert.Equal(2, workspace.Counts.Open);
        Assert.Equal(1, workspace.Counts.WaitingForMe);
        Assert.Equal(1, workspace.Counts.InProgress);
        Assert.Equal(0, workspace.Counts.ToDecide);
    }

    [Fact]
    public async Task A_reply_from_support_that_the_requester_has_not_answered_is_marked_new_until_they_write()
    {
        var rig = await CreateAsync();
        var id = await rig.Host.RaiseHardwareAsync();
        await CommentAsync(rig, id, Ravi, Roles.Requester, "It does not start.");
        rig.Host.Clock.Advance(TimeSpan.FromMinutes(5));
        await CommentAsync(rig, id, Sam, Roles.Assignee, "Which charger do you use?");

        await rig.AskAsync("any news?");
        Assert.Equal(1, rig.Asked[0].Workspace.Counts.NewReplies);
        Assert.True(rig.Asked[0].Workspace.Open[0].Notes[^1].IsNew);
        Assert.Contains("Support wrote and you have not answered", rig.Asked[0].Workspace.Open[0].Reasons.Single(reason => reason.StartsWith("Support wrote", StringComparison.Ordinal)));

        await CommentAsync(rig, id, Ravi, Roles.Requester, "The original one.");
        await rig.AskAsync("any news?");
        Assert.Equal(0, rig.Asked[1].Workspace.Counts.NewReplies);
        Assert.DoesNotContain(rig.Asked[1].Workspace.Open[0].Notes, note => note.IsNew);
    }

    [Fact]
    public async Task Nothing_the_model_reads_holds_a_reference_a_name_or_an_address()
    {
        var rig = await CreateAsync();
        var id = await rig.Host.RaiseHardwareAsync();
        await WithReferenceAsync(rig, id, "IT-000101");
        await CommentAsync(rig, id, Ravi, Roles.Requester, "Ravi Requester here, write to ravi.r@example.com about LT-0042 please");
        await CommentAsync(rig, id, Sam, Roles.Assignee, "Sam Assignee is looking at it");

        await rig.AskAsync("what did Sam say on IT-000101? mail ravi.r@example.com");

        foreach (var request in rig.Asked)
        {
            var data = AiPrompt.RequesterData(request);
            Assert.DoesNotContain("IT-000101", data);
            Assert.DoesNotContain("Sam Assignee", data);
            Assert.DoesNotContain("ravi.r@example.com", data);
            Assert.DoesNotContain("LT-0042", data);
        }

        var asked = rig.Asked.Single();
        Assert.Equal("[REQ_1]", asked.Workspace.Open[0].Handle);
        Assert.StartsWith("[NAME_", asked.Workspace.Open[0].Assignee);
        Assert.Contains("[REQ_1]", asked.Messages[^1].Text);
        Assert.Contains("[EMAIL_", asked.Messages[^1].Text);
        Assert.DoesNotContain("Sam", asked.Messages[^1].Text);
    }

    [Fact]
    public async Task The_answer_gets_its_real_references_and_names_back_and_the_cards_come_from_the_database()
    {
        var rig = await CreateAsync();
        var id = await rig.Host.RaiseHardwareAsync();
        await WithReferenceAsync(rig, id, "IT-000101");
        rig.Respond = _ => Rig.Model(Said("[REQ_1] is with [NAME_1] and is not urgent.", "[REQ_1]"));

        var answer = await rig.AskAsync("where is my laptop request?");

        Assert.Equal("IT-000101 is with Sam Assignee and is not urgent.", answer.Text);
        Assert.Equal("ai", answer.Source);
        Assert.Equal("AI answer", answer.Label);
        var card = Assert.Single(answer.Requests);
        Assert.Equal(id, card.Id);
        Assert.Equal("IT-000101", card.Reference);
        Assert.Equal("Laptop will not boot", card.Title);
    }

    [Fact]
    public async Task A_question_that_is_not_about_the_help_desk_gets_the_fixed_refusal_and_no_cards()
    {
        var rig = await CreateAsync();
        await rig.Host.RaiseHardwareAsync();
        rig.Respond = _ => Rig.Model(new AssistantTurn(false, null, [], [], null));

        var answer = await rig.AskAsync("write me a poem");

        Assert.False(answer.OnTopic);
        Assert.Equal(RequesterAssistantService.OffTopicReply, answer.Text);
        Assert.Empty(answer.Requests);
        Assert.False(answer.SuggestNewRequest);
    }

    [Fact]
    public async Task Someone_who_wants_something_new_is_offered_the_new_request_page_with_the_answer()
    {
        var rig = await CreateAsync();
        await rig.Host.RaiseHardwareAsync();
        rig.Respond = _ => Rig.Model(new AssistantTurn(true, "I cannot raise it for you, use the button below.", [], [], null, true));

        var answer = await rig.AskAsync("my pc is not working");

        Assert.True(answer.OnTopic);
        Assert.True(answer.SuggestNewRequest);
        Assert.Equal("I cannot raise it for you, use the button below.", answer.Text);
    }

    [Fact]
    public async Task A_question_about_the_requests_they_have_is_not_offered_the_new_request_page()
    {
        var rig = await CreateAsync();
        await rig.Host.RaiseHardwareAsync();
        rig.Respond = _ => Rig.Model(new AssistantTurn(true, "You have one open request.", [], [], null));

        var answer = await rig.AskAsync("what is the status of my requests?");

        Assert.False(answer.SuggestNewRequest);
    }

    [Fact]
    public async Task Without_a_model_the_basic_answer_offers_the_new_request_page_for_a_fault()
    {
        var rig = await CreateAsync();
        await rig.Host.RaiseHardwareAsync();

        var answer = await rig.AskAsync("my pc is not working");

        Assert.Equal("basic", answer.Source);
        Assert.True(answer.SuggestNewRequest);
        Assert.StartsWith("I cannot raise a request myself", answer.Text);
        Assert.Empty(answer.Requests);
    }

    [Fact]
    public async Task The_manager_sees_the_approval_waiting_for_their_decision_and_the_requester_sees_who_it_waits_for()
    {
        var rig = await CreateAsync();
        var vpn = await rig.Host.RaiseVpnAsync(Ravi);

        await rig.AskAsync("is something waiting for my decision?", Meera);
        var asManager = rig.Asked[0].Workspace;
        var decision = Assert.Single(asManager.ToDecide);
        Assert.Equal(1, asManager.Counts.ToDecide);
        Assert.StartsWith("[NAME_", decision.AskedBy);
        Assert.Equal("Waiting for Approval", decision.Status);
        Assert.Empty(asManager.Open);
        Assert.Empty(decision.Notes);

        await rig.AskAsync("who has to approve my VPN?", Ravi);
        var own = Assert.Single(rig.Asked[1].Workspace.Open);
        Assert.Equal(vpn.Id, (await rig.Host.Db.Requests.SingleAsync(item => item.Id == vpn.Id)).Id);
        Assert.StartsWith("an approval from [NAME_", own.WaitingOn);
        Assert.Contains("your reporting manager", own.WaitingOn);
        Assert.Empty(rig.Asked[1].Workspace.ToDecide);
    }

    [Fact]
    public async Task An_approver_is_given_what_the_approval_page_shows_and_never_the_support_teams_words_about_it()
    {
        var rig = await CreateAsync();
        var vpn = await rig.Host.RaiseVpnAsync(Ravi);
        var stored = await rig.Host.Db.Requests.SingleAsync(item => item.Id == vpn.Id);
        stored.VpnReason = "Work at the client site, ask ravi.r@example.com";
        stored.VpnStartDate = new DateOnly(2027, 1, 4);
        stored.VpnDurationMonths = 2;
        await rig.Host.Db.SaveChangesAsync();
        await CommentAsync(rig, vpn.Id, Asha, Roles.Admin, "ZEBRA-4471 internal", isInternal: true);

        var answer = await rig.AskAsync("should I approve this?", Meera);

        var facts = Assert.Single(rig.Asked.Single().Workspace.ToDecide).ToDecide!;
        Assert.StartsWith("Work at the client site", facts.Reason);
        Assert.Contains("access from 2027-01-04 for 2 months, to 2027-03-03", facts.Facts);
        Assert.Contains(facts.Facts, fact => fact.Contains("always needs an approval", StringComparison.Ordinal));
        Assert.DoesNotContain("has waited too long", facts.Facts);
        Assert.Null(facts.Note);
        var data = AiPrompt.RequesterData(rig.Asked.Single());
        Assert.DoesNotContain("ravi.r@example.com", data);
        Assert.DoesNotContain("ZEBRA", data);
        Assert.StartsWith("The decision is yours", answer.Text);
        Assert.Contains("Ravi", answer.Text);
        Assert.Single(answer.Requests);
    }

    [Fact]
    public async Task An_approval_that_waits_too_long_says_so()
    {
        var rig = await CreateAsync();
        await rig.Host.RaiseVpnAsync(Ravi);
        rig.Host.Clock.Advance(TimeSpan.FromDays(7));

        await rig.AskAsync("should I approve this?", Meera);

        Assert.Contains("has waited too long", rig.Asked.Single().Workspace.ToDecide[0].ToDecide!.Facts);
    }

    [Fact]
    public async Task The_approvers_note_is_new_and_says_what_it_is_but_support_is_not_said_to_wait_for_an_answer()
    {
        var rig = await CreateAsync();
        var vpn = await rig.Host.RaiseVpnAsync(Ravi);
        await rig.Host.Approvals.ApproveAsync(Meera, Roles.Requester, vpn.Id, new ApproveRequestDto("Fine for this project.", null), CancellationToken.None);

        await rig.AskAsync("do I need to do anything?");

        var ticket = Assert.Single(rig.Asked.Single().Workspace.Open);
        var note = Assert.Single(ticket.Notes);
        Assert.True(note.IsNew);
        Assert.Equal("note with the approval", note.About);
        Assert.Empty(ticket.Reasons);
        Assert.Equal(1, rig.Asked.Single().Workspace.Counts.NewReplies);
    }

    [Fact]
    public async Task What_happened_to_a_request_is_told_in_words()
    {
        var rig = await CreateAsync();
        var id = await rig.Host.RaiseHardwareAsync();
        await rig.Host.StartAsync(id);
        await HoldForInformationAsync(rig, id);
        rig.Respond = request => request.IsLastRound
            ? Rig.Model(Said("Support asked for the asset tag.", "[REQ_1]"))
            : Rig.Model(new AssistantTurn(true, null, [], ["[REQ_1]"], null));

        await rig.AskAsync("what happened to my laptop request?");

        var thread = Assert.Single(rig.Asked[1].Threads);
        Assert.Contains(thread.Events, item => item.EndsWith("put on hold, waiting for information from the requester", StringComparison.Ordinal));
        Assert.DoesNotContain(thread.Events, item => item.Contains("BlockedWaitingForApproval", StringComparison.Ordinal));
        Assert.Equal("asked for information when putting it on hold", thread.Notes[^1].About);
    }

    [Fact]
    public async Task A_resolved_request_can_be_rated_until_it_is_and_the_rating_is_shown()
    {
        var rig = await CreateAsync();
        var id = await rig.Host.RaiseHardwareAsync();
        await rig.Host.StartAsync(id);
        await rig.Host.ResolveAsync(id);

        await rig.AskAsync("anything to rate?");
        Assert.True(rig.Asked[0].Workspace.Resolved[0].CanRate);
        Assert.Equal(1, rig.Asked[0].Workspace.Counts.ToRate);
        Assert.Equal(1, rig.Asked[0].Workspace.Counts.Resolved);
        Assert.Equal(0, rig.Asked[0].Workspace.Counts.Rated);

        await rig.Host.Ratings.RateAsync(Ravi, Roles.Requester, id, new RateRequestDto(4, null), CancellationToken.None);
        await rig.AskAsync("anything to rate?");
        Assert.False(rig.Asked[1].Workspace.Resolved[0].CanRate);
        Assert.Equal(4, rig.Asked[1].Workspace.Resolved[0].Rating);
        Assert.Equal(0, rig.Asked[1].Workspace.Counts.ToRate);
        Assert.Equal(1, rig.Asked[1].Workspace.Counts.Rated);
    }

    [Fact]
    public async Task The_catalogue_says_what_each_kind_of_request_needs_and_how_long_support_aims_for()
    {
        var rig = await CreateAsync();

        await rig.AskAsync("how long does a VPN request take?");

        var catalogue = rig.Asked.Single().Workspace.Catalogue;
        Assert.NotEmpty(catalogue);
        Assert.All(catalogue, item => Assert.False(string.IsNullOrWhiteSpace(item.Target)));
        var vpn = Assert.Single(catalogue, item => item.Name.Contains("VPN", StringComparison.OrdinalIgnoreCase));
        Assert.Contains("approval", vpn.Needs);
    }

    [Fact]
    public async Task The_model_may_ask_once_for_the_public_conversation_of_its_own_request_and_is_then_given_it()
    {
        var rig = await CreateAsync();
        var id = await rig.Host.RaiseHardwareAsync();
        for (var index = 1; index <= 5; index++)
        {
            await CommentAsync(rig, id, index % 2 == 1 ? Ravi : Sam, index % 2 == 1 ? Roles.Requester : Roles.Assignee, $"Public message number {index}");
        }

        await CommentAsync(rig, id, Sam, Roles.Assignee, "SECRET internal remark", isInternal: true);
        rig.Respond = request => request.IsLastRound
            ? Rig.Model(Said("It started after the update.", "[REQ_1]"))
            : Rig.Model(new AssistantTurn(true, null, [], ["[REQ_1]"], null));

        var answer = await rig.AskAsync("what was said on my laptop request from the start?");

        Assert.Equal(2, rig.Asked.Count);
        Assert.False(rig.Asked[0].IsLastRound);
        Assert.True(rig.Asked[1].IsLastRound);
        var thread = Assert.Single(rig.Asked[1].Threads);
        Assert.Equal(5, thread.Notes.Count);
        Assert.DoesNotContain(thread.Notes, note => note.Text.Contains("SECRET", StringComparison.Ordinal));
        Assert.Equal("It started after the update.", answer.Text);
    }

    [Fact]
    public async Task What_support_says_about_who_should_have_the_request_never_reaches_the_model()
    {
        var rig = await CreateAsync();
        var id = await rig.Host.RaiseHardwareAsync();
        await rig.Host.ReassignAsks.AskAsync(Sam, Roles.Assignee, id, new ReassignAskDto("ZEBRA wrong team", null), CancellationToken.None);
        rig.Respond = request => request.IsLastRound
            ? Rig.Model(Said("Support has it.", "[REQ_1]"))
            : Rig.Model(new AssistantTurn(true, null, [], ["[REQ_1]"], null));

        await rig.AskAsync("what happened to my laptop request?");

        Assert.NotEmpty(Assert.Single(rig.Asked[1].Threads).Events);
        Assert.DoesNotContain("ZEBRA", AiPrompt.RequesterData(rig.Asked[1]));
        Assert.DoesNotContain("reassign", AiPrompt.RequesterData(rig.Asked[1]), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task A_request_the_model_asks_about_that_is_an_approval_of_somebody_else_gives_no_conversation()
    {
        var rig = await CreateAsync();
        await rig.Host.RaiseVpnAsync(Ravi);
        rig.Respond = request => request.IsLastRound
            ? Rig.Model(Said("It is waiting for you.", "[REQ_1]"))
            : Rig.Model(new AssistantTurn(true, null, [], ["[REQ_1]"], null));

        await rig.AskAsync("what is the conversation on it?", Meera);

        Assert.Empty(rig.Asked[1].Threads);
    }

    [Fact]
    public async Task Older_resolved_requests_are_added_when_the_model_asks_for_them()
    {
        var rig = await CreateAsync();
        var id = await rig.Host.RaiseHardwareAsync();
        await rig.Host.StartAsync(id);
        await rig.Host.ResolveAsync(id);
        rig.Host.Clock.Advance(TimeSpan.FromDays(30));
        rig.Respond = request => request.IsLastRound
            ? Rig.Model(Said("One was resolved a month ago.", "[REQ_1]"))
            : Rig.Model(new AssistantTurn(true, null, [], [], 60));

        var answer = await rig.AskAsync("what did I have resolved last month?");

        Assert.Empty(rig.Asked[0].Workspace.Resolved);
        Assert.Single(rig.Asked[1].Workspace.Resolved);
        Assert.Equal(60, rig.Asked[1].Workspace.ResolvedDays);
        Assert.Single(answer.Requests);
    }

    [Fact]
    public async Task The_basic_answer_lists_what_needs_the_requester_and_a_question_is_logged_without_its_text()
    {
        var rig = await CreateAsync();
        var id = await rig.Host.RaiseHardwareAsync();
        await rig.Host.StartAsync(id);
        await HoldForInformationAsync(rig, id);

        var answer = await rig.AskAsync("do I need to do anything?");

        Assert.Equal("basic", answer.Source);
        Assert.Equal("Basic answer", answer.Label);
        Assert.StartsWith("These need you:", answer.Text);
        Assert.Contains("Support is waiting for your information", answer.Text);
        Assert.Single(answer.Requests);
        var row = await rig.Host.Db.AiInteractions.SingleAsync();
        Assert.Equal(AiInteractionKind.Assistant, row.Kind);
        Assert.Equal(Ravi, row.UserId);
    }

    [Fact]
    public async Task A_reference_typed_for_another_persons_request_is_not_looked_up()
    {
        var rig = await CreateAsync();
        var others = await rig.Host.RaiseHardwareAsync();
        await WithReferenceAsync(rig, others, "IT-000777");
        var request = await rig.Host.Db.Requests.SingleAsync(item => item.Id == others);
        request.RequesterId = Priya;
        await rig.Host.Db.SaveChangesAsync();

        await rig.AskAsync("what is going on with IT-000777?");

        var asked = rig.Asked.Single();
        Assert.Empty(asked.Tickets);
        Assert.Empty(asked.Workspace.Open);
    }
}
