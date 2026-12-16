using HelpDesk.Api.Domain.Constants;
using HelpDesk.Api.Domain.Entities;
using HelpDesk.Api.Domain.Enums;
using HelpDesk.Api.Dtos;
using HelpDesk.Api.Infrastructure.Email;
using Microsoft.EntityFrameworkCore;
using Xunit;
using static HelpDesk.UnitTests.Services.WorkflowTestHost;

namespace HelpDesk.UnitTests.Services.Notifications;

public class RequestNotifierTests
{
    private const int Hardware = 1;

    private static string Address(int userId) => $"{userId}@helpdesk.local";

    private static IEnumerable<OutboundEmail> To(WorkflowTestHost host, int userId, string name) =>
        host.Outbox.Sent.Where(email => email.RecipientId == userId && email.Event == name);

    private static async Task<int> RaiseLinkedAsync(WorkflowTestHost host, int assigneeId = Sam)
    {
        host.Db.AssigneeSubCategories.Add(new AssigneeSubCategory { AssigneeId = assigneeId, SubCategoryId = Hardware, CreatedAt = host.Clock.GetUtcNow() });
        await host.Db.SaveChangesAsync();
        var created = await host.Requests.CreateAsync(
            Ravi,
            new CreateRequestDto("Laptop will not boot", "It shows a black screen after the update.", Hardware, "LT-0042", DeviceType.Laptop, null),
            default);
        host.Outbox.Sent.Clear();
        return created.Id;
    }

    [Fact]
    public async Task A_new_assigned_request_sends_the_confirmation_to_the_requester_and_the_assignment_emails_to_both()
    {
        var host = await CreateAsync();
        host.Db.AssigneeSubCategories.Add(new AssigneeSubCategory { AssigneeId = Sam, SubCategoryId = Hardware, CreatedAt = host.Clock.GetUtcNow() });
        await host.Db.SaveChangesAsync();

        await host.Requests.CreateAsync(
            Ravi,
            new CreateRequestDto("Laptop will not boot", "It shows a black screen after the update.", Hardware, "LT-0042", DeviceType.Laptop, null),
            default);

        Assert.Equal(new[] { "Created", "Assigned", "Assigned" }, host.Outbox.Sent.Select(email => email.Event));
        Assert.Equal(new[] { Address(Ravi), Address(Sam), Address(Ravi) }, host.Outbox.Sent.Select(email => email.Message.To));
        Assert.Contains("We received your request", host.Outbox.Sent[0].Message.Subject);
        Assert.Contains("assigned to you", host.Outbox.Sent[1].Message.Subject);
        Assert.Contains("Sam Assignee", host.Outbox.Sent[2].Message.HtmlBody);
        Assert.DoesNotContain(host.Outbox.Sent, email => email.Event == "NoAssignee");
    }

    [Fact]
    public async Task Every_email_has_the_title_the_status_and_a_link_to_the_request()
    {
        var host = await CreateAsync();
        var id = await RaiseLinkedAsync(host);
        await host.StartAsync(id);

        var email = To(host, Ravi, "StatusChanged").Single().Message;

        Assert.Contains("Laptop will not boot", email.HtmlBody);
        Assert.Contains("In Progress", email.HtmlBody);
        Assert.Contains($"https://helpdesk.test/requests/{id}", email.HtmlBody);
        Assert.Contains($"https://helpdesk.test/requests/{id}", email.TextBody);
    }

    [Fact]
    public async Task When_nobody_is_available_the_request_is_still_saved_and_the_admin_is_told()
    {
        var host = await CreateAsync();

        var created = await host.Requests.CreateAsync(
            Ravi,
            new CreateRequestDto("Laptop will not boot", "It shows a black screen after the update.", Hardware, "LT-0042", DeviceType.Laptop, null),
            default);

        Assert.Null(created.AssigneeName);
        Assert.Equal(RequestStatus.New, created.Status);
        Assert.Equal(new[] { "Created", "NoAssignee" }, host.Outbox.Sent.Select(email => email.Event));
        var alert = host.Outbox.Sent.Single(email => email.Event == "NoAssignee");
        Assert.Equal(Address(Asha), alert.Message.To);
        Assert.Contains("No Assignee is available", alert.Message.Subject);
    }

    [Fact]
    public async Task A_status_change_emails_the_requester_and_the_assignee_with_the_old_and_new_status()
    {
        var host = await CreateAsync();
        var id = await RaiseLinkedAsync(host);

        await host.StartAsync(id);

        Assert.Equal(new[] { Address(Ravi), Address(Sam) }, host.Outbox.Sent.Select(email => email.Message.To));
        Assert.All(host.Outbox.Sent, email => Assert.Equal("StatusChanged", email.Event));
        Assert.All(host.Outbox.Sent, email =>
        {
            Assert.Contains("changed from New to In Progress", email.Message.HtmlBody);
            Assert.Contains("Status changed to In Progress", email.Message.Subject);
        });
    }

    [Fact]
    public async Task A_hold_for_information_carries_the_question_to_the_requester()
    {
        var host = await CreateAsync();
        var id = await RaiseLinkedAsync(host);
        await host.StartAsync(id);
        host.Outbox.Sent.Clear();

        await host.Workflow.ChangeStatusAsync(
            Sam,
            Roles.Assignee,
            id,
            new ChangeStatusDto(RequestStatus.BlockedWaitingForApproval, HoldReason.Information, "Which laptop model is it?", null),
            default);

        var email = To(host, Ravi, "ReplyNeeded").Single().Message;
        Assert.Contains("Which laptop model is it?", email.HtmlBody);
        Assert.Contains("Blocked / Waiting (Information)", email.HtmlBody);
        Assert.Contains($"https://helpdesk.test/requests/{id}", email.HtmlBody);
    }

    [Fact]
    public async Task A_hold_for_information_tells_the_requester_plainly_that_support_needs_a_reply()
    {
        var host = await CreateAsync();
        var id = await RaiseLinkedAsync(host);
        await host.StartAsync(id);
        host.Outbox.Sent.Clear();

        await host.Workflow.ChangeStatusAsync(
            Sam,
            Roles.Assignee,
            id,
            new ChangeStatusDto(RequestStatus.BlockedWaitingForApproval, HoldReason.Information, "Which laptop model is it?", null),
            default);

        var email = To(host, Ravi, "ReplyNeeded").Single().Message;
        Assert.Contains("Support needs your reply", email.Subject);
        Assert.DoesNotContain("Status changed", email.Subject);
        Assert.Empty(To(host, Ravi, "StatusChanged"));
        var bell = await host.Db.Notifications.SingleAsync(item => item.UserId == Ravi && item.Type == "ReplyNeeded");
        Assert.Equal("Support is waiting for your reply", bell.Title);
        Assert.Equal(id, bell.RequestId);
    }

    [Theory]
    [InlineData(HoldReason.Approval)]
    [InlineData(HoldReason.ThirdParty)]
    public async Task A_hold_for_another_reason_stays_a_routine_status_change(HoldReason reason)
    {
        var host = await CreateAsync();
        var id = await RaiseLinkedAsync(host);
        await host.StartAsync(id);
        host.Outbox.Sent.Clear();

        var response = await host.Workflow.ChangeStatusAsync(
            Sam,
            Roles.Assignee,
            id,
            new ChangeStatusDto(RequestStatus.BlockedWaitingForApproval, reason, "Waiting on someone else.", null),
            default);

        Assert.NotNull(response);
        Assert.Empty(To(host, Ravi, "ReplyNeeded"));
        Assert.Contains("Status changed to", To(host, Ravi, "StatusChanged").Single().Message.Subject);
    }

    [Fact]
    public async Task A_resolution_goes_to_the_requester_as_the_resolved_email_with_the_resolution_comment()
    {
        var host = await CreateAsync();
        var id = await RaiseLinkedAsync(host);
        await host.StartAsync(id);
        host.Outbox.Sent.Clear();

        await host.ResolveAsync(id);

        var resolved = To(host, Ravi, "Resolved").Single().Message;
        Assert.Contains("was resolved", resolved.Subject);
        Assert.Contains("Replaced the battery.", resolved.HtmlBody);
        Assert.Contains("Resolution", resolved.HtmlBody);
        Assert.Empty(To(host, Ravi, "StatusChanged"));
        Assert.Single(To(host, Sam, "StatusChanged"));
    }

    [Fact]
    public async Task A_reopened_request_emails_the_requester_and_the_assignee_with_the_reason()
    {
        var host = await CreateAsync();
        var id = await RaiseLinkedAsync(host);
        await host.StartAsync(id);
        await host.ResolveAsync(id);
        host.Outbox.Sent.Clear();

        await host.Workflow.ReopenAsync(Ravi, Roles.Requester, id, new ReopenRequestDto("The screen still flickers.", null), default);

        Assert.Equal(new[] { Address(Ravi), Address(Sam) }, host.Outbox.Sent.Select(email => email.Message.To));
        Assert.All(host.Outbox.Sent, email =>
        {
            Assert.Equal("Reopened", email.Event);
            Assert.Contains("The screen still flickers.", email.Message.HtmlBody);
        });
    }

    [Fact]
    public async Task A_refused_change_sends_nothing()
    {
        var host = await CreateAsync();
        var id = await RaiseLinkedAsync(host);

        await Assert.ThrowsAnyAsync<Exception>(() => host.ResolveAsync(id));

        Assert.Empty(host.Outbox.Sent);
    }

    [Fact]
    public async Task Text_from_users_is_encoded_and_internal_notes_never_appear()
    {
        var host = await CreateAsync();
        var id = await RaiseLinkedAsync(host);
        await host.Comments.AddAsync(Sam, Roles.Assignee, id, new AddCommentDto("Internal secret: the admin password is hunter2", true), default);
        var request = await host.Db.Requests.SingleAsync();
        request.Title = "<script>alert(1)</script>";
        await host.Db.SaveChangesAsync();
        host.Outbox.Sent.Clear();

        await host.StartAsync(id);

        var html = host.Outbox.Sent[0].Message.HtmlBody;
        Assert.DoesNotContain("<script>", html);
        Assert.Contains("&lt;script&gt;", html);
        Assert.DoesNotContain("hunter2", string.Join(' ', host.Outbox.Sent.Select(email => email.Message.HtmlBody + email.Message.TextBody)));
    }

    [Fact]
    public async Task A_deactivated_assignee_or_a_user_without_an_address_is_skipped_and_the_others_still_get_theirs()
    {
        var host = await CreateAsync();
        var id = await RaiseLinkedAsync(host);
        (await host.Db.Users.SingleAsync(user => user.Id == Sam)).IsActive = false;
        await host.Db.SaveChangesAsync();

        await host.StartAsync(id, Asha, Roles.Admin);

        Assert.Equal(new[] { Address(Ravi) }, host.Outbox.Sent.Select(email => email.Message.To));
    }
}
