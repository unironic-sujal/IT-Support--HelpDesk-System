using HelpDesk.Api.Common.Errors;
using HelpDesk.Api.Domain.Constants;
using HelpDesk.Api.Domain.Entities;
using HelpDesk.Api.Domain.Enums;
using HelpDesk.Api.Dtos;
using HelpDesk.Api.Infrastructure.Ai;
using HelpDesk.Api.Services;
using HelpDesk.UnitTests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Moq;
using Xunit;
using static HelpDesk.UnitTests.Services.WorkflowTestHost;

namespace HelpDesk.UnitTests.Services;

public class AdminAssistantServiceTests
{
    internal sealed class Rig(WorkflowTestHost host, AdminAssistantService sut, AdminAssistantTools tools)
    {
        public WorkflowTestHost Host { get; } = host;

        public AdminAssistantTools Tools { get; } = tools;

        public List<AdminAssistRequest> Asked { get; } = [];

        /// <summary>What the "model" says. By default the basic rules answer, as when no model is set up.</summary>
        public Func<AdminAssistRequest, AiResult<AdminTurn>> Respond { get; set; } = request => Basic(request);

        public static AiResult<AdminTurn> Basic(AdminAssistRequest request) => new(AdminAssistantRules.Answer(request), true, RuleBasedAiProvider.Name);

        public static AiResult<AdminTurn> Model(AdminTurn turn) => new(turn, false, "Gemini");

        public Task<AdminAssistantAnswerDto> AskAsync(string question, int offset = 0) =>
            sut.AskAsync(Asha, new AssistantAskDto([new AssistantMessageDto(true, question)], offset), CancellationToken.None);

        public Task<IReadOnlyList<AdminAttentionDto>> AttentionAsync(int offset = 0) => sut.AttentionAsync(offset, CancellationToken.None);

        public AdminAssistantContext Context() => new(["Sam Assignee", "Ravi Requester", "Neha Assignee", "Asha Admin", "Priya Requester", "Meera Manager"], [(1, "Hardware")], TimeSpan.Zero);

        public Task<AdminToolResult> LookAsync(AdminAssistantContext context, string name, params (string Name, string Value)[] args) =>
            Tools.RunAsync(AdminSample.Call(name, args), context, Host.Clock.GetUtcNow(), CancellationToken.None);
    }

    internal static async Task<Rig> CreateAsync(bool featureOn = true)
    {
        var host = await WorkflowTestHost.CreateAsync();
        var ai = new Mock<IAiService>();
        var features = new Mock<IAiFeatures>();
        features.SetupGet(item => item.AdminAssistantEnabled).Returns(featureOn);
        var tools = new AdminAssistantTools(host.Db, host.Settings, new ReportService(host.Db, host.Settings, host.Clock, features.Object));
        var options = Microsoft.Extensions.Options.Options.Create(new AiOptions());
        var sut = new AdminAssistantService(host.Db, ai.Object, features.Object, new AiInteractionLog(host.Db, host.Clock), host.Settings, tools, host.Clock, options);
        var rig = new Rig(host, sut, tools);
        ai.Setup(item => item.AssistAdminAsync(It.IsAny<AdminAssistRequest>(), It.IsAny<CancellationToken>()))
            .Callback((AdminAssistRequest request, CancellationToken _) => rig.Asked.Add(request))
            .ReturnsAsync((AdminAssistRequest request, CancellationToken _) => rig.Respond(request));
        return rig;
    }

    private static async Task WithReferenceAsync(Rig rig, int id, string reference)
    {
        var request = await rig.Host.Db.Requests.SingleAsync(item => item.Id == id);
        request.Reference = reference;
        await rig.Host.Db.SaveChangesAsync();
    }

    private static string TokenOf(AdminAssistRequest request, string name)
    {
        // The staff table shows people by placeholder; Sam holds the work in these tests, so the busiest is Sam.
        Assert.NotEmpty(request.Overview.Staff);
        return name == "busiest" ? request.Overview.Staff.OrderByDescending(person => person.Open).First().Who : request.Overview.Staff[0].Who;
    }

    [Fact]
    public async Task The_assistant_is_not_available_when_it_is_switched_off_and_nothing_is_asked()
    {
        var rig = await CreateAsync(featureOn: false);

        await Assert.ThrowsAsync<NotFoundException>(() => rig.AskAsync("hello"));
        await Assert.ThrowsAsync<NotFoundException>(() => rig.AttentionAsync());

        Assert.Empty(rig.Asked);
    }

    [Theory]
    [InlineData(841)]
    [InlineData(-841)]
    [InlineData(9000)]
    public async Task The_attention_list_is_refused_for_a_time_zone_that_is_not_one(int offset)
    {
        var rig = await CreateAsync();

        await Assert.ThrowsAsync<FluentValidation.ValidationException>(() => rig.AttentionAsync(offset));
        Assert.NotNull(await rig.AttentionAsync(840));
        Assert.NotNull(await rig.AttentionAsync(-840));
    }

    [Fact]
    public async Task The_overview_has_the_counts_of_the_whole_help_desk_worked_out_by_the_code()
    {
        var rig = await CreateAsync();
        var started = await rig.Host.RaiseHardwareAsync();
        await rig.Host.StartAsync(started);
        await rig.Host.RaiseHardwareAsync();
        await rig.Host.RaiseHardwareAsync(assigneeId: null);
        var done = await rig.Host.RaiseHardwareAsync();
        await rig.Host.StartAsync(done);
        await rig.Host.ResolveAsync(done);

        await rig.AskAsync("how are we doing?");

        var counts = rig.Asked.Single().Overview.Counts;
        Assert.Equal(3, counts.Open);
        Assert.Equal(2, counts.New);
        Assert.Equal(1, counts.InProgress);
        Assert.Equal(1, counts.Unassigned);
        Assert.Equal(4, counts.CreatedToday);
        Assert.Equal(1, counts.ResolvedToday);
        var sam = rig.Asked.Single().Overview.Staff.Single(person => person.Open == 2);
        Assert.Equal("Assignee", sam.Role);
    }

    [Fact]
    public async Task No_real_name_address_or_reference_reaches_the_model_and_people_are_placeholders()
    {
        var rig = await CreateAsync();
        var id = await rig.Host.RaiseHardwareAsync();
        await WithReferenceAsync(rig, id, "IT-000101");
        await rig.Host.Comments.AddAsync(Sam, Roles.Assignee, id, new AddCommentDto("Ask ravi@example.com or Priya Requester about it.", false), CancellationToken.None);

        rig.Respond = request => request.Round == 1
            ? Rig.Model(AdminSample.Looks(AdminSample.Call("request", ("request", "[REQ_1]"))))
            : Rig.Model(AdminSample.Said("Done."));
        await rig.AskAsync("what is going on with IT-000101?");

        Assert.Equal(2, rig.Asked.Count);
        foreach (var asked in rig.Asked)
        {
            var data = AiPrompt.AdminData(asked);
            Assert.DoesNotContain("Sam Assignee", data);
            Assert.DoesNotContain("Ravi Requester", data);
            Assert.DoesNotContain("Priya Requester", data);
            Assert.DoesNotContain("@helpdesk.local", data);
            Assert.DoesNotContain("ravi@example.com", data);
            Assert.DoesNotContain("IT-000101", data);
        }

        Assert.Contains("[REQ_1]", AiPrompt.AdminData(rig.Asked[0]));
        Assert.StartsWith("[NAME_", rig.Asked[0].Overview.Staff.First(person => person.Open > 0).Who);
    }

    [Fact]
    public async Task A_look_is_carried_out_and_its_facts_go_back_to_the_model_and_the_answer_gets_real_names_references_and_cards()
    {
        var rig = await CreateAsync();
        var first = await rig.Host.RaiseHardwareAsync();
        await WithReferenceAsync(rig, first, "IT-000101");
        var second = await rig.Host.RaiseOutageAsync();
        await WithReferenceAsync(rig, second, "IT-000102");
        await rig.Host.RaiseHardwareAsync(assigneeId: Neha);

        string? sam = null;
        rig.Respond = request =>
        {
            if (request.Round == 1)
            {
                sam = TokenOf(request, "busiest");
                return Rig.Model(AdminSample.Looks(AdminSample.Call("requests", ("status", "Open"), ("assignee", sam))));
            }

            return Rig.Model(new AdminTurn(true, $"{sam} holds [REQ_1] and [REQ_2].", ["[REQ_2]", "[REQ_1]"], [AdminSample.Link(AdminLinks.Requests, ("assignee", sam!))], []));
        };

        var answer = await rig.AskAsync("what does the busiest person hold?");

        Assert.Equal(2, rig.Asked.Count);
        Assert.Empty(rig.Asked[0].Results);
        var result = Assert.Single(rig.Asked[1].Results);
        Assert.Equal("requests", result.Name);
        Assert.Equal("2 requests match (status Open, assigned to " + sam + ").", result.Lines[0]);
        Assert.Contains(result.Lines, line => line.StartsWith("[REQ_1] ", StringComparison.Ordinal) || line.StartsWith("[REQ_2] ", StringComparison.Ordinal));
        Assert.DoesNotContain(result.Lines, line => line.Contains("Sam Assignee", StringComparison.Ordinal) || line.Contains("Ravi Requester", StringComparison.Ordinal));

        Assert.Equal("ai", answer.Source);
        // The outage has the earlier service level deadline, so it is listed first and is [REQ_1].
        Assert.Equal("Sam Assignee holds IT-000102 and IT-000101.", answer.Text);
        Assert.Equal(["IT-000101", "IT-000102"], answer.Requests.Select(card => card.Reference));
        Assert.Contains(answer.Checked, line => line.Contains("assigned") || line.Contains("Sam Assignee"));
        Assert.DoesNotContain(answer.Checked, line => line.Contains("[NAME_", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Links_are_built_by_the_code_and_one_that_does_not_pass_is_left_out()
    {
        var rig = await CreateAsync();
        var id = await rig.Host.RaiseHardwareAsync();
        await WithReferenceAsync(rig, id, "IT-000101");

        rig.Respond = request =>
        {
            var sam = TokenOf(request, "busiest");
            return Rig.Model(new AdminTurn(
                true,
                $"Look at [REQ_1] and {sam}.",
                [],
                [
                    AdminSample.Link(AdminLinks.Requests, ("view", "Overdue"), ("assignee", sam)),
                    new AdminLink(AdminLinks.Request, "[REQ_1]", new Dictionary<string, string>()),
                    AdminSample.Link("elsewhere"),
                    AdminSample.Link(AdminLinks.Requests, ("view", "Everything")),
                    AdminSample.Link(AdminLinks.Requests, ("assignee", "[NAME_99]")),
                    AdminSample.Link(AdminLinks.Routing),
                    AdminSample.Link(AdminLinks.Routing),
                    AdminSample.Link(AdminLinks.Dashboard),
                    AdminSample.Link(AdminLinks.Audit),
                ],
                []));
        };
        // The model can only know [REQ_1] because the Admin typed its reference.
        var answer = await rig.AskAsync("tell me about IT-000101");

        Assert.Equal(["/admin/requests", "/requests/" + id, "/admin/routing", "/dashboard"], answer.Links.Select(link => link.Path));
        var overdue = answer.Links[0];
        Assert.Equal("Overdue", overdue.Query["view"]);
        Assert.Equal(Sam.ToString(), overdue.Query["assigneeId"]);
        Assert.Contains("Sam Assignee", overdue.Label);
        Assert.Equal("Open IT-000101", answer.Links[1].Label);
        Assert.Equal(AdminLinks.MaxLinks, answer.Links.Count);
    }

    [Fact]
    public async Task What_the_admin_types_is_turned_into_tokens_before_the_model_reads_it()
    {
        var rig = await CreateAsync();
        var id = await rig.Host.RaiseHardwareAsync();
        await WithReferenceAsync(rig, id, "IT-000101");

        await rig.AskAsync("Is IT-000101 with Sam or Neha Assignee? Mail me at boss@example.com");

        var question = rig.Asked.Single().Messages.Single().Text;
        Assert.DoesNotContain("IT-000101", question);
        Assert.DoesNotContain("Sam", question);
        Assert.DoesNotContain("Neha", question);
        Assert.DoesNotContain("boss@example.com", question);
        Assert.Contains("[REQ_1]", question);
        Assert.Matches(@"\[NAME_\d+\] or \[NAME_\d+\]", question);
        Assert.Contains("[EMAIL_", question);
    }

    [Fact]
    public async Task A_model_that_keeps_asking_is_stopped_after_a_few_looks_and_the_last_round_is_a_must_answer()
    {
        var rig = await CreateAsync();
        await rig.Host.RaiseHardwareAsync();
        rig.Respond = request => request.IsLastRound
            ? Rig.Basic(request)
            : Rig.Model(AdminSample.Looks(AdminSample.Call("routing"), AdminSample.Call("catalogue"), AdminSample.Call("settings", ("prefix", "Sla"))));

        var answer = await rig.AskAsync("everything about everything");

        Assert.Equal("basic", answer.Source);
        Assert.Equal(4, rig.Asked.Count);
        Assert.True(rig.Asked[^1].IsLastRound);
        Assert.Equal(AdminTools.MaxLooks, rig.Asked[^1].Results.Count);
        Assert.Empty(answer.Checked);
    }

    [Fact]
    public async Task A_look_that_is_asked_wrongly_answers_with_what_was_wrong_so_the_model_can_try_again()
    {
        var rig = await CreateAsync();
        await rig.Host.RaiseHardwareAsync();
        rig.Respond = request => request.Round == 1
            ? Rig.Model(AdminSample.Looks(AdminSample.Call("request", ("request", "[REQ_9]")), AdminSample.Call("requests", ("status", "Sleeping")), AdminSample.Call("requests", ("limit", "500"))))
            : Rig.Model(AdminSample.Said("Could not look."));

        await rig.AskAsync("show me stuff");

        var results = rig.Asked[1].Results;
        Assert.Equal(3, results.Count);
        Assert.Equal("That look could not be carried out: [REQ_9] is not a request you were given.", results[0].Lines.Single());
        Assert.Contains("status must be New, InProgress, OnHold, Resolved or Open", results[1].Lines.Single());
        Assert.Contains("limit must be a whole number from 1 to 25", results[2].Lines.Single());
    }

    [Fact]
    public async Task A_question_that_is_not_about_the_help_desk_gets_the_help_desks_own_refusal()
    {
        var rig = await CreateAsync();
        rig.Respond = _ => Rig.Model(new AdminTurn(false, null, [], [], []));

        var answer = await rig.AskAsync("write me a poem");

        Assert.False(answer.OnTopic);
        Assert.Equal(AdminAssistantService.OffTopicReply, answer.Text);
        Assert.Empty(answer.Requests);
        Assert.Empty(answer.Links);
    }

    [Fact]
    public async Task An_answer_that_grows_past_what_the_chat_takes_when_the_names_are_put_back_is_cut_so_the_next_question_is_not_refused()
    {
        var rig = await CreateAsync();
        await rig.Host.RaiseHardwareAsync();
        rig.Respond = request =>
        {
            var sam = request.Overview.Staff.Single(person => person.Open == 1).Who;
            return Rig.Model(AdminSample.Said(string.Concat(Enumerable.Repeat($"{sam} ", 200))));
        };

        var answer = await rig.AskAsync("who has work?");

        Assert.Equal(AdminChecks.MaxShownLength, answer.Text.Length);
        Assert.EndsWith("…", answer.Text, StringComparison.Ordinal);
        Assert.StartsWith("Sam Assignee Sam Assignee", answer.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("[NAME_", answer.Text);
    }

    [Fact]
    public async Task The_basic_answer_has_the_real_names_put_back_and_the_screens_to_open()
    {
        var rig = await CreateAsync();
        await rig.Host.RaiseHardwareAsync();
        await rig.Host.RaiseHardwareAsync();

        var answer = await rig.AskAsync("who is the busiest?");

        Assert.Equal("basic", answer.Source);
        Assert.Equal("Basic answer", answer.Label);
        Assert.Contains("Sam Assignee: 2 open", answer.Text);
        Assert.DoesNotContain("[NAME_", answer.Text);
        Assert.Contains(answer.Links, link => link.Path == "/dashboard");
    }

    [Fact]
    public async Task The_basic_answer_to_a_question_about_one_request_gives_its_card_and_link_and_says_why_it_cannot_say_more()
    {
        var rig = await CreateAsync();
        var id = await rig.Host.RaiseHardwareAsync();
        await WithReferenceAsync(rig, id, "IT-000101");

        var answer = await rig.AskAsync("why is IT-000101 taking so long and who has it?");

        Assert.Equal("basic", answer.Source);
        Assert.Contains("IT-000101", answer.Text);
        Assert.DoesNotContain("[REQ_", answer.Text);
        Assert.DoesNotContain("busiest", answer.Text);
        Assert.Equal(["IT-000101"], answer.Requests.Select(card => card.Reference));
        Assert.Contains(answer.Links, link => link.Path == $"/requests/{id}");
    }

    [Fact]
    public async Task One_use_of_the_assistant_is_counted_without_what_was_asked()
    {
        var rig = await CreateAsync();

        await rig.AskAsync("what needs my attention?");

        var row = await rig.Host.Db.AiInteractions.SingleAsync();
        Assert.Equal(AiInteractionKind.Assistant, row.Kind);
        Assert.Equal(Asha, row.UserId);
        Assert.True(row.IsFallback);
    }

    [Fact]
    public async Task The_attention_list_comes_from_rules_with_real_names_and_links()
    {
        var rig = await CreateAsync();
        await rig.Host.RaiseHardwareAsync(assigneeId: null);
        var id = await rig.Host.RaiseHardwareAsync();
        await rig.Host.StartAsync(id);
        await rig.Host.Db.Users.Where(user => user.Id == Neha).ForEachAsync(user => user.IsAvailable = false);
        await rig.Host.Db.SaveChangesAsync();
        rig.Host.Clock.Advance(TimeSpan.FromHours(30));

        var items = await rig.AttentionAsync();

        Assert.Contains(items, item => item.Text.Contains("has no Assignee", StringComparison.Ordinal) && item.Link?.Query["view"] == "Unassigned" && item.Severity == "high");
        Assert.Contains(items, item => item.Text.Contains("overdue", StringComparison.Ordinal) && item.Link?.Path == "/admin/requests");
        Assert.DoesNotContain(items, item => item.Text.Contains("[NAME_", StringComparison.Ordinal));
        Assert.Equal(items.OrderBy(item => item.Severity switch { "high" => 0, "medium" => 1, _ => 2 }).Select(item => item.Text), items.Select(item => item.Text));
    }

    [Fact]
    public async Task A_sub_category_with_open_requests_and_nobody_available_is_flagged_with_the_reason()
    {
        var rig = await CreateAsync();
        await rig.Host.RaiseHardwareAsync(assigneeId: null);

        var items = await rig.AttentionAsync();

        var gap = Assert.Single(items, item => item.Text.StartsWith("Hardware has 1 open request", StringComparison.Ordinal));
        Assert.Equal("high", gap.Severity);
        Assert.Contains("no Assignee is linked to it", gap.Text);
        Assert.Equal("/admin/routing", gap.Link!.Path);
    }

    [Fact]
    public async Task An_assignee_who_asks_to_hand_a_request_over_is_flagged_with_the_list_of_them()
    {
        var rig = await CreateAsync();
        var id = await rig.Host.RaiseHardwareAsync();
        await rig.Host.ReassignAsks.AskAsync(Sam, Roles.Assignee, id, new ReassignAskDto("Wrong team.", null), default);

        var items = await rig.AttentionAsync();

        var flagged = Assert.Single(items, item => item.Text.StartsWith("1 request has an Assignee who asks", StringComparison.Ordinal));
        Assert.Equal("ReassignAsked", flagged.Link!.Query["view"]);

        rig.Host.Clock.Advance(TimeSpan.FromHours(5));
        Assert.Contains(await rig.AttentionAsync(), item => item.Text.EndsWith("(asked 5 hours ago).", StringComparison.Ordinal));
    }

    private static async Task<int> HeldForInformationAsync(Rig rig)
    {
        var id = await rig.Host.RaiseHardwareAsync();
        await rig.Host.StartAsync(id);
        await rig.Host.Workflow.ChangeStatusAsync(Sam, Roles.Assignee, id, new ChangeStatusDto(RequestStatus.BlockedWaitingForApproval, HoldReason.Information, "Which update was it?", null), CancellationToken.None);
        return id;
    }

    [Fact]
    public async Task A_hold_counts_as_waiting_for_the_requester_only_until_they_answer()
    {
        var rig = await CreateAsync();
        var id = await HeldForInformationAsync(rig);

        await rig.AskAsync("how are we doing?");
        rig.Host.Clock.Advance(TimeSpan.FromHours(1));
        await rig.Host.Comments.AddAsync(Ravi, Roles.Requester, id, new AddCommentDto("The one from Monday.", false), CancellationToken.None);
        await rig.AskAsync("how are we doing?");

        var before = rig.Asked[0].Overview;
        var after = rig.Asked[1].Overview;
        Assert.Equal((1, 0), (before.Counts.WaitingForRequester, before.Counts.RequesterReplied));
        Assert.Equal((0, 1), (after.Counts.WaitingForRequester, after.Counts.RequesterReplied));
        var sam = after.Staff.Single(person => person.Open == 1);
        Assert.Equal((0, 1), (sam.WaitingForRequester, sam.RequesterReplied));
    }

    [Fact]
    public async Task An_unanswered_question_is_flagged_after_the_reminder_time_and_an_answer_nobody_picked_up_after_a_day()
    {
        var rig = await CreateAsync();
        var id = await HeldForInformationAsync(rig);
        rig.Host.Clock.Advance(TimeSpan.FromDays(4));

        var waiting = await rig.AttentionAsync();
        Assert.Contains(waiting, item => item.Text.Contains("for the Requester's reply", StringComparison.Ordinal));
        Assert.DoesNotContain(waiting, item => item.Text.Contains("although the Requester answered", StringComparison.Ordinal));

        await rig.Host.Comments.AddAsync(Ravi, Roles.Requester, id, new AddCommentDto("The one from Monday.", false), CancellationToken.None);
        var fresh = await rig.AttentionAsync();
        Assert.DoesNotContain(fresh, item => item.Text.Contains("for the Requester's reply", StringComparison.Ordinal));
        Assert.DoesNotContain(fresh, item => item.Text.Contains("although the Requester answered", StringComparison.Ordinal));

        // A second message does not start the wait again: the first answer is the one that was missed.
        rig.Host.Clock.Advance(TimeSpan.FromHours(23));
        await rig.Host.Comments.AddAsync(Ravi, Roles.Requester, id, new AddCommentDto("Any news?", false), CancellationToken.None);
        rig.Host.Clock.Advance(TimeSpan.FromHours(2));
        var missed = Assert.Single(await rig.AttentionAsync(), item => item.Text.Contains("although the Requester answered", StringComparison.Ordinal));
        Assert.Equal("1 request is still on hold although the Requester answered more than 24 hours ago.", missed.Text);
        Assert.Equal(("BlockedWaitingForApproval", "All Requests: on hold"), (missed.Link!.Query["status"], missed.Link.Label));
    }

    [Fact]
    public async Task Low_satisfaction_sends_the_admin_to_the_trends_tab()
    {
        var rig = await CreateAsync();
        for (var index = 0; index < 3; index++)
        {
            var id = await rig.Host.RaiseHardwareAsync();
            await rig.Host.StartAsync(id);
            await rig.Host.ResolveAsync(id);
            await rig.Host.Ratings.RateAsync(Ravi, Roles.Requester, id, new RateRequestDto(1, null), CancellationToken.None);
        }

        var low = Assert.Single(await rig.AttentionAsync(), item => item.Text.StartsWith("Satisfaction is low", StringComparison.Ordinal));

        Assert.Equal("/dashboard/trends", low.Link!.Path);
    }

    [Fact]
    public async Task A_link_that_searches_for_a_person_carries_their_real_name_and_one_for_dates_carries_the_dates()
    {
        var rig = await CreateAsync();
        await rig.Host.RaiseHardwareAsync();
        rig.Respond = request => Rig.Model(new AdminTurn(
            true,
            "Here.",
            [],
            [
                AdminSample.Link(AdminLinks.Requests, ("search", TokenOf(request, "busiest"))),
                AdminSample.Link(AdminLinks.Requests, ("createdFrom", "2026-12-01")),
            ],
            []));

        var answer = await rig.AskAsync("what is new?");

        Assert.Equal("Sam Assignee", answer.Links[0].Query["search"]);
        Assert.Equal("2026-12-01", answer.Links[1].Query["createdFrom"]);
        Assert.Equal("All Requests: created from 2026-12-01", answer.Links[1].Label);
    }

    [Fact]
    public async Task An_unavailable_person_who_still_holds_work_is_flagged_by_name()
    {
        var rig = await CreateAsync();
        await rig.Host.RaiseHardwareAsync();
        (await rig.Host.Db.Users.SingleAsync(user => user.Id == Sam)).IsAvailable = false;
        await rig.Host.Db.SaveChangesAsync();

        var items = await rig.AttentionAsync();

        var flagged = Assert.Single(items, item => item.Text.Contains("is marked not available", StringComparison.Ordinal));
        Assert.StartsWith("Sam Assignee is marked not available but still has 1 open request", flagged.Text);
        Assert.Equal(Sam.ToString(), flagged.Link!.Query["assigneeId"]);
    }
}

public class AdminAssistantToolsTests
{
    private static Task<AdminAssistantServiceTests.Rig> NewRigAsync() => AdminAssistantServiceTests.CreateAsync();

    [Fact]
    public async Task Requests_are_counted_and_listed_with_what_the_code_worked_out()
    {
        var rig = await NewRigAsync();
        var one = await rig.Host.RaiseHardwareAsync();
        await rig.Host.StartAsync(one);
        await rig.Host.RaiseHardwareAsync();
        await rig.Host.RaiseHardwareAsync(assigneeId: null);
        var context = rig.Context();

        var all = await rig.LookAsync(context, "requests", ("status", "Open"));
        var none = await rig.LookAsync(context, "requests", ("assignee", "none"));
        var running = await rig.LookAsync(context, "requests", ("status", "InProgress"));

        Assert.Equal("3 requests match (status Open).", all.Lines[0]);
        Assert.Contains("By priority: Medium 3.", all.Lines);
        Assert.Contains(all.Lines, line => line.StartsWith("By Assignee: ", StringComparison.Ordinal) && line.Contains("none 1", StringComparison.Ordinal));
        Assert.Equal("1 request matches (no Assignee).", none.Lines[0]);
        Assert.Equal("1 request matches (status InProgress).", running.Lines[0]);
        Assert.Equal(3, all.Lines.Count(line => line.StartsWith("  title: Laptop will not boot", StringComparison.Ordinal)));
        Assert.DoesNotContain(all.Lines, line => line.Contains("Sam Assignee", StringComparison.Ordinal) || line.Contains("Ravi Requester", StringComparison.Ordinal));
    }

    [Fact]
    public async Task The_service_level_filters_use_the_same_test_as_the_dashboard()
    {
        var rig = await NewRigAsync();
        var id = await rig.Host.RaiseHardwareAsync();
        await rig.Host.StartAsync(id);
        var context = rig.Context();

        Assert.Equal("0 requests match (Overdue).", (await rig.LookAsync(context, "requests", ("sla", "Overdue"))).Lines[0]);

        rig.Host.Clock.Advance(TimeSpan.FromDays(3));

        var overdue = await rig.LookAsync(context, "requests", ("sla", "Overdue"));
        Assert.Equal("1 request matches (Overdue).", overdue.Lines[0]);
        Assert.Contains(overdue.Lines, line => line.Contains("overdue by", StringComparison.Ordinal));
        Assert.Equal("1 request matches (created more than 2 days ago).", (await rig.LookAsync(context, "requests", ("olderThanDays", "2"))).Lines[0]);
        Assert.Equal("0 requests match (created in the last 2 days).", (await rig.LookAsync(context, "requests", ("createdWithinDays", "2"))).Lines[0]);
    }

    [Fact]
    public async Task Requests_can_be_found_by_who_raised_them_whose_turn_it_is_and_by_an_ask_to_hand_over()
    {
        var rig = await NewRigAsync();
        var held = await rig.Host.RaiseHardwareAsync();
        await rig.Host.StartAsync(held);
        await rig.Host.Workflow.ChangeStatusAsync(Sam, Roles.Assignee, held, new ChangeStatusDto(RequestStatus.BlockedWaitingForApproval, HoldReason.Information, "Which update was it?", null), CancellationToken.None);
        var asked = await rig.Host.RaiseHardwareAsync();
        await rig.Host.ReassignAsks.AskAsync(Sam, Roles.Assignee, asked, new ReassignAskDto("Not my area, call me on 9876543210.", null), CancellationToken.None);
        var context = rig.Context();
        var ravi = context.Person(Ravi, "Ravi Requester");
        var priya = context.Person(Priya, "Priya Requester");

        var awaited = await rig.LookAsync(context, "requests", ("reply", "Awaited"));
        rig.Host.Clock.Advance(TimeSpan.FromMinutes(5));
        await rig.Host.Comments.AddAsync(Ravi, Roles.Requester, held, new AddCommentDto("The one from Monday.", false), CancellationToken.None);
        var answered = await rig.LookAsync(context, "requests", ("reply", "Answered"));
        var handOver = await rig.LookAsync(context, "requests", ("reassignAsked", "true"));

        Assert.Equal("1 request matches (waiting for the Requester's answer).", awaited.Lines[0]);
        Assert.Contains(awaited.Lines, line => line.Contains("Blocked / Waiting (waiting for the Requester's answer)", StringComparison.Ordinal));
        Assert.Equal("1 request matches (on hold although the Requester has answered).", answered.Lines[0]);
        Assert.Contains(answered.Lines, line => line.Contains("(the Requester has answered, so its Assignee can go on)", StringComparison.Ordinal));
        Assert.Equal("1 request matches (the Assignee asks to hand it over).", handOver.Lines[0]);
        Assert.Contains(handOver.Lines, line => line.Contains("its Assignee asks for it to go to someone else since", StringComparison.Ordinal) && line.Contains("Not my area", StringComparison.Ordinal));
        Assert.DoesNotContain(handOver.Lines, line => line.Contains("9876543210", StringComparison.Ordinal));
        Assert.StartsWith("2 requests match", (await rig.LookAsync(context, "requests", ("requester", ravi))).Lines[0], StringComparison.Ordinal);
        Assert.StartsWith("0 requests match", (await rig.LookAsync(context, "requests", ("requester", priya))).Lines[0], StringComparison.Ordinal);
        Assert.Contains("reply must be Awaited or Answered", (await rig.LookAsync(context, "requests", ("reply", "Maybe"))).Lines.Single());

        var sam = await rig.LookAsync(context, "person", ("who", context.Person(Sam, "Sam Assignee")));
        Assert.Contains("1 of them is still on hold although the Requester has answered.", sam.Lines);
        Assert.Contains("Asks for 1 request to go to someone else.", sam.Lines);
    }

    [Fact]
    public async Task An_approval_an_assignee_asked_for_shows_why_and_the_message_of_the_hold_says_what_it_is()
    {
        var rig = await NewRigAsync();
        var id = await rig.Host.RaiseHardwareAsync();
        await rig.Host.StartAsync(id);
        await rig.Host.Workflow.ChangeStatusAsync(Sam, Roles.Assignee, id, new ChangeStatusDto(RequestStatus.BlockedWaitingForApproval, HoldReason.Approval, "It needs a new battery.", null), CancellationToken.None);
        var context = rig.Context();

        var pending = await rig.LookAsync(context, "approvals");
        var token = pending.Lines[1].Split(' ')[0];
        var detail = string.Join('\n', (await rig.LookAsync(context, "request", ("request", token))).Lines);

        Assert.Contains("  asked because: It needs a new battery.", pending.Lines);
        Assert.Contains("asked because: It needs a new battery.", detail);
        Assert.Contains("(put it on hold to ask for approval): It needs a new battery.", detail);
        Assert.Contains("put on hold, waiting for approval", detail);
    }

    [Fact]
    public async Task Accounts_still_on_a_password_an_admin_set_are_marked_and_can_be_listed()
    {
        var rig = await NewRigAsync();
        (await rig.Host.Db.Users.SingleAsync(user => user.Id == Priya)).MustChangePassword = true;
        await rig.Host.Db.SaveChangesAsync();
        var context = rig.Context();

        var list = await rig.LookAsync(context, "users", ("state", "temporaryPassword"));

        Assert.StartsWith("1 user matches (temporaryPassword)", list.Lines[0], StringComparison.Ordinal);
        Assert.Contains("has not chosen their own password yet", list.Lines[1]);
        Assert.Contains("has not chosen their own password yet", (await rig.LookAsync(context, "person", ("who", context.Person(Priya, "Priya Requester")))).Lines[0]);
    }

    [Fact]
    public async Task One_request_shows_its_internal_notes_history_and_approvals_with_private_details_removed()
    {
        var rig = await NewRigAsync();
        var id = await rig.Host.RaiseHardwareAsync();
        await rig.Host.StartAsync(id);
        await rig.Host.Comments.AddAsync(Ravi, Roles.Requester, id, new AddCommentDto("Call me on 9876543210 or write to ravi@example.com.", false), CancellationToken.None);
        await rig.Host.Comments.AddAsync(Sam, Roles.Assignee, id, new AddCommentDto("Probably the board, see http://wiki.local/boards", true), CancellationToken.None);
        var context = rig.Context();
        var list = await rig.LookAsync(context, "requests");
        var token = list.Lines.First(line => line.StartsWith("[REQ_", StringComparison.Ordinal)).Split(' ')[0];

        var detail = await rig.LookAsync(context, "request", ("request", token));

        var text = string.Join('\n', detail.Lines);
        Assert.Contains("internal note", text);
        Assert.Contains("requester", text);
        Assert.Contains("description: It shows a black screen after the update.", text);
        Assert.Contains("work started", text);
        Assert.Contains("SLA target", text);
        Assert.DoesNotContain("9876543210", text);
        Assert.DoesNotContain("ravi@example.com", text);
        Assert.DoesNotContain("wiki.local", text);
        Assert.DoesNotContain("Sam Assignee", text);
        Assert.Contains("[PHONE_", text);
        Assert.Contains("[EMAIL_", text);
        Assert.Contains("[URL_", text);
    }

    [Fact]
    public async Task Users_are_listed_without_email_addresses_and_filtered()
    {
        var rig = await NewRigAsync();
        (await rig.Host.Db.Users.SingleAsync(user => user.Id == Neha)).IsAvailable = false;
        await rig.Host.Db.SaveChangesAsync();
        var context = rig.Context();

        var everyone = await rig.LookAsync(context, "users");
        var assignees = await rig.LookAsync(context, "users", ("role", "assignee"));
        var away = await rig.LookAsync(context, "users", ("state", "unavailable"));
        var parentless = await rig.LookAsync(context, "users", ("noManager", "true"));

        Assert.StartsWith("6 users match (no filter): Admin 1, Assignee 2, Requester 3.", everyone.Lines[0]);
        Assert.DoesNotContain(everyone.Lines, line => line.Contains("@helpdesk.local", StringComparison.Ordinal));
        Assert.DoesNotContain(everyone.Lines, line => line.Contains("Sam Assignee", StringComparison.Ordinal));
        Assert.StartsWith("2 users match (Assignee)", assignees.Lines[0]);
        Assert.StartsWith("1 user matches (unavailable)", away.Lines[0]);
        Assert.Contains(away.Lines, line => line.Contains("not available", StringComparison.Ordinal));
        Assert.StartsWith("2 users match", parentless.Lines[0]);
    }

    [Fact]
    public async Task A_person_is_shown_in_depth_by_token_and_an_unknown_token_is_refused()
    {
        var rig = await NewRigAsync();
        var id = await rig.Host.RaiseHardwareAsync();
        await rig.Host.StartAsync(id);
        var context = rig.Context();
        var token = context.Person(Sam, "Sam Assignee");

        var person = await rig.LookAsync(context, "person", ("who", token));
        var stranger = await rig.LookAsync(context, "person", ("who", "[NAME_77]"));

        Assert.StartsWith($"{token} Assignee | active | available", person.Lines[0]);
        Assert.Contains("Holds 1 open: In Progress 1; overdue 0; at risk 0.", person.Lines);
        Assert.Contains("Is linked to no sub-category, so is never given a request automatically.", person.Lines);
        Assert.Equal("That look could not be carried out: [NAME_77] is not a person you were given.", stranger.Lines.Single());
    }

    [Fact]
    public async Task Routing_shows_who_can_take_new_requests_and_flags_a_sub_category_nobody_can()
    {
        var rig = await NewRigAsync();
        rig.Host.Db.AssigneeSubCategories.Add(new AssigneeSubCategory { AssigneeId = Sam, SubCategoryId = 1, CreatedAt = rig.Host.Clock.GetUtcNow() });
        rig.Host.Db.AssigneeSubCategories.Add(new AssigneeSubCategory { AssigneeId = Neha, SubCategoryId = 1, CreatedAt = rig.Host.Clock.GetUtcNow() });
        (await rig.Host.Db.Users.SingleAsync(user => user.Id == Neha)).IsAvailable = false;
        await rig.Host.Db.SaveChangesAsync();
        var context = rig.Context();

        var hardware = await rig.LookAsync(context, "routing", ("subCategory", "Hardware"));

        Assert.Contains(hardware.Lines, line => line.StartsWith("Hardware: open 0 (unassigned 0) | can take new requests: 1 of 2 linked", StringComparison.Ordinal));
        Assert.Contains(hardware.Lines, line => line.Contains("not available", StringComparison.Ordinal));

        (await rig.Host.Db.Users.SingleAsync(user => user.Id == Sam)).IsAvailable = false;
        await rig.Host.Db.SaveChangesAsync();

        var after = await rig.LookAsync(rig.Context(), "routing", ("subCategory", "Hardware"));
        Assert.Contains(after.Lines, line => line.EndsWith("(NOBODY CAN TAKE NEW REQUESTS)", StringComparison.Ordinal));
        Assert.StartsWith("That look could not be carried out: there is no sub-category called Nowhere", (await rig.LookAsync(rig.Context(), "routing", ("subCategory", "Nowhere"))).Lines.Single());
    }

    [Fact]
    public async Task Pending_approvals_show_who_must_decide_and_flag_the_ones_waiting_too_long()
    {
        var rig = await NewRigAsync();
        await rig.Host.RaiseVpnAsync();
        var context = rig.Context();

        var fresh = await rig.LookAsync(context, "approvals");
        rig.Host.Clock.Advance(TimeSpan.FromDays(5));
        var stale = await rig.LookAsync(context, "approvals");

        Assert.Equal("1 approval is waiting for a decision.", fresh.Lines[0]);
        Assert.DoesNotContain(fresh.Lines, line => line.Contains("WAITING TOO LONG", StringComparison.Ordinal));
        Assert.Contains(stale.Lines, line => line.Contains("WAITING TOO LONG", StringComparison.Ordinal) && line.Contains("the requester's reporting manager", StringComparison.Ordinal));
        Assert.DoesNotContain(stale.Lines, line => line.Contains("Meera Manager", StringComparison.Ordinal));
    }

    [Fact]
    public async Task The_report_sets_the_days_beside_the_days_before_with_the_dashboards_own_figures()
    {
        var rig = await NewRigAsync();
        var id = await rig.Host.RaiseHardwareAsync();
        await rig.Host.StartAsync(id);
        await rig.Host.ResolveAsync(id);
        await rig.Host.RaiseHardwareAsync();

        var report = await rig.LookAsync(rig.Context(), "report", ("days", "7"));

        Assert.Equal("The last 7 days (2026-11-25 to 2026-12-01) beside the 7 days before (2026-11-18 to 2026-11-24):", report.Lines[0]);
        Assert.Equal("raised 2 (before 0)", report.Lines[1]);
        Assert.Equal("resolved 1 (before 0)", report.Lines[2]);
        Assert.Contains("raised by priority: Medium 2", report.Lines);
        Assert.Contains(report.Lines, line => line.StartsWith("  Hardware: 2 raised, 1 resolved", StringComparison.Ordinal));
        Assert.Contains(report.Lines, line => line.StartsWith("per day (raised / resolved): ", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Ratings_come_lowest_first_with_the_comment_redacted_and_the_assignee_as_a_token()
    {
        var rig = await NewRigAsync();
        var id = await rig.Host.RaiseHardwareAsync();
        await rig.Host.StartAsync(id);
        await rig.Host.ResolveAsync(id);
        rig.Host.Db.RequestRatings.Add(new RequestRating { RequestId = id, Score = 2, Comment = "Slow. Write to me at ravi@example.com", RatedAt = rig.Host.Clock.GetUtcNow() });
        await rig.Host.Db.SaveChangesAsync();

        var ratings = await rig.LookAsync(rig.Context(), "ratings", ("maxScore", "3"));

        Assert.Equal("1 rating (the last 30 days, scores up to 3).", ratings.Lines[0]);
        Assert.Equal("Average 2.0 of 5.", ratings.Lines[1]);
        var line = ratings.Lines.Single(item => item.StartsWith("[REQ_1] 2 of 5", StringComparison.Ordinal));
        Assert.Contains("Slow. Write to me at [EMAIL_", line);
        Assert.DoesNotContain("ravi@example.com", line);
        Assert.DoesNotContain("Sam Assignee", line);
    }

    [Fact]
    public async Task Ratings_are_averaged_per_sub_category_lowest_first_and_can_be_limited_to_one()
    {
        var rig = await NewRigAsync();
        var id = await rig.Host.RaiseHardwareAsync();
        await rig.Host.StartAsync(id);
        await rig.Host.ResolveAsync(id);
        rig.Host.Db.RequestRatings.Add(new RequestRating { RequestId = id, Score = 4, RatedAt = rig.Host.Clock.GetUtcNow() });
        await rig.Host.Db.SaveChangesAsync();

        var all = await rig.LookAsync(rig.Context(), "ratings");
        var one = await rig.LookAsync(rig.Context(), "ratings", ("subCategory", "Hardware"));
        var wrong = await rig.LookAsync(rig.Context(), "ratings", ("subCategory", "Nonsense"));

        Assert.Contains("By sub-category, lowest average first:", all.Lines);
        Assert.Contains(all.Lines, line => line.StartsWith("Hardware: 4.0 from 1 rating", StringComparison.Ordinal));
        Assert.Contains("1 rating (the last 30 days, sub-category Hardware).", one.Lines);
        Assert.Contains(wrong.Lines, line => line.Contains("no sub-category called Nonsense", StringComparison.Ordinal));
    }

    [Fact]
    public async Task The_audit_log_is_summarised_and_listed_with_people_as_tokens()
    {
        var rig = await NewRigAsync();
        var now = rig.Host.Clock.GetUtcNow();
        rig.Host.Db.AuditEntries.Add(new AuditEntry { ActorId = Asha, Action = AuditActions.PasswordSet, TargetUserId = Ravi, CreatedAt = now.AddHours(-2), Detail = "Temporary password for ravi@example.com" });
        rig.Host.Db.AuditEntries.Add(new AuditEntry { ActorId = Asha, Action = AuditActions.UserDeactivated, TargetUserId = Priya, CreatedAt = now.AddDays(-20) });
        await rig.Host.Db.SaveChangesAsync();

        var recent = await rig.LookAsync(rig.Context(), "audit");
        var wide = await rig.LookAsync(rig.Context(), "audit", ("days", "30"), ("action", "UserDeactivated"));

        Assert.Equal("1 audit entry (the last 7 days).", recent.Lines[0]);
        Assert.Contains("By action: password set 1.", recent.Lines);
        var entry = Assert.Single(recent.Lines, line => line.Contains("password set by", StringComparison.Ordinal));
        Assert.DoesNotContain("Asha Admin", entry);
        Assert.DoesNotContain("ravi@example.com", entry);
        Assert.Equal("1 audit entry (the last 30 days, UserDeactivated).", wide.Lines[0]);
        Assert.StartsWith("That look could not be carried out: action must be one of", (await rig.LookAsync(rig.Context(), "audit", ("action", "Nonsense"))).Lines.Single());
    }

    [Fact]
    public async Task Settings_are_listed_by_prefix_and_say_that_there_is_no_screen_for_them()
    {
        var rig = await NewRigAsync();
        var seeded = await rig.Host.Db.AppSettings.CountAsync(setting => setting.Key.StartsWith("Sla"));

        var settings = await rig.LookAsync(rig.Context(), "settings", ("prefix", "Sla"));

        Assert.Equal($"{seeded} settings. They are read when the API starts, and there is no screen for them.", settings.Lines[0]);
        Assert.Equal(seeded + 1, settings.Lines.Count);
        Assert.Contains(settings.Lines, line => line.StartsWith("Sla.Medium.Minutes = ", StringComparison.Ordinal));
    }

    [Fact]
    public async Task The_catalogue_look_shows_the_sub_category_rules_and_how_many_requests_it_had()
    {
        var rig = await NewRigAsync();
        await rig.Host.RaiseHardwareAsync();

        var hardware = await rig.LookAsync(rig.Context(), "catalogue", ("subCategory", "Hardware"));

        Assert.Equal("1 sub-category called Hardware.", hardware.Lines[0]);
        Assert.Contains("raised in 30 days 1", hardware.Lines[1]);
        Assert.Contains("no approval", hardware.Lines[1]);
        Assert.Contains("default priority Medium", hardware.Lines[1]);
    }

    [Fact]
    public async Task Whatever_matches_only_a_few_dozen_lines_come_back_and_the_rest_are_counted()
    {
        var rig = await NewRigAsync();
        for (var index = 0; index < 100; index++)
        {
            rig.Host.Db.AppSettings.Add(new AppSetting { Key = $"Zz.Setting{index:000}", Value = "1", ValueType = "int", Description = "Filler.", UpdatedAt = rig.Host.Clock.GetUtcNow() });
        }

        await rig.Host.Db.SaveChangesAsync();

        var capped = (await rig.LookAsync(rig.Context(), "settings", ("prefix", "Zz"))).Lines;

        Assert.Equal(AdminAssistantTools.MaxLines + 1, capped.Count);
        Assert.Equal("(31 more lines are not shown)", capped[^1]);
    }
}
