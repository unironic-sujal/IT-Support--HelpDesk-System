using FluentValidation;
using HelpDesk.Api.Common.Errors;
using HelpDesk.Api.Domain.Constants;
using HelpDesk.Api.Domain.Enums;
using HelpDesk.Api.Dtos;
using Microsoft.EntityFrameworkCore;
using Xunit;
using static HelpDesk.UnitTests.Services.WorkflowTestHost;

namespace HelpDesk.UnitTests.Services;

public class ManualAssignmentTests
{
    private static AssignRequestDto To(int assigneeId) => new(assigneeId, null);

    [Fact]
    public async Task An_admin_assigns_an_unassigned_request_and_the_history_and_emails_follow()
    {
        var host = await CreateAsync();
        var id = await host.RaiseHardwareAsync(assigneeId: null);
        host.Outbox.Sent.Clear();

        var detail = await host.Workflow.AssignAsync(Asha, Roles.Admin, id, To(Neha), default);

        Assert.Equal("Neha Assignee", detail.AssigneeName);
        var entry = await host.Db.RequestHistories.SingleAsync(item => item.EventType == HistoryEventType.Assigned);
        Assert.Null(entry.OldValue);
        Assert.Equal("Neha Assignee", entry.NewValue);
        Assert.Equal(Asha, entry.ActorUserId);
        Assert.Equal(new[] { "Assigned", "Assigned" }, host.Outbox.Sent.Select(email => email.Event));
        Assert.Contains($"{Neha}@helpdesk.local", host.Outbox.Sent.Select(email => email.Message.To));
        Assert.Contains($"{Ravi}@helpdesk.local", host.Outbox.Sent.Select(email => email.Message.To));
    }

    [Fact]
    public async Task Reassigning_records_the_old_and_the_new_assignee_and_keeps_the_status()
    {
        var host = await CreateAsync();
        var id = await host.RaiseHardwareAsync(Sam);
        await host.StartAsync(id);

        var detail = await host.Workflow.AssignAsync(Asha, Roles.Admin, id, To(Neha), default);

        Assert.Equal(RequestStatus.InProgress, detail.Status);
        var entry = await host.Db.RequestHistories.SingleAsync(item => item.EventType == HistoryEventType.Assigned);
        Assert.Equal("Sam Assignee", entry.OldValue);
        Assert.Equal("Neha Assignee", entry.NewValue);
        Assert.Equal(host.Clock.GetUtcNow(), (await host.Db.Users.SingleAsync(user => user.Id == Neha)).LastAssignedAt);
    }

    [Fact]
    public async Task The_previous_assignee_can_no_longer_see_the_request()
    {
        var host = await CreateAsync();
        var id = await host.RaiseHardwareAsync(Sam);

        await host.Workflow.AssignAsync(Asha, Roles.Admin, id, To(Neha), default);

        await Assert.ThrowsAsync<NotFoundException>(() => host.Requests.GetByIdAsync(Sam, Roles.Assignee, id, default));
        Assert.Equal("Neha Assignee", (await host.Requests.GetByIdAsync(Neha, Roles.Assignee, id, default)).AssigneeName);
    }

    [Fact]
    public async Task An_unavailable_assignee_can_still_be_chosen_by_an_admin_to_cover_work()
    {
        var host = await CreateAsync();
        var id = await host.RaiseHardwareAsync(Sam);
        (await host.Db.Users.SingleAsync(user => user.Id == Neha)).IsAvailable = false;
        await host.Db.SaveChangesAsync();

        var detail = await host.Workflow.AssignAsync(Asha, Roles.Admin, id, To(Neha), default);

        Assert.Equal("Neha Assignee", detail.AssigneeName);
    }

    [Fact]
    public async Task Only_an_admin_may_assign()
    {
        var host = await CreateAsync();
        var id = await host.RaiseHardwareAsync(Sam);

        await Assert.ThrowsAsync<ForbiddenException>(() => host.Workflow.AssignAsync(Sam, Roles.Assignee, id, To(Neha), default));
        await Assert.ThrowsAsync<ForbiddenException>(() => host.Workflow.AssignAsync(Ravi, Roles.Requester, id, To(Neha), default));
        await Assert.ThrowsAsync<NotFoundException>(() => host.Workflow.AssignAsync(Priya, Roles.Requester, id, To(Neha), default));
        await Assert.ThrowsAsync<NotFoundException>(() => host.Workflow.AssignAsync(Neha, Roles.Assignee, id, To(Neha), default));
    }

    [Fact]
    public async Task A_resolved_request_is_refused_with_a_conflict()
    {
        var host = await CreateAsync();
        var id = await host.RaiseHardwareAsync(Sam);
        await host.StartAsync(id);
        await host.ResolveAsync(id);

        await Assert.ThrowsAsync<ConflictException>(() => host.Workflow.AssignAsync(Asha, Roles.Admin, id, To(Neha), default));
    }

    [Theory]
    [InlineData(Ravi)]
    [InlineData(Asha)]
    [InlineData(9999)]
    public async Task Only_an_active_assignee_can_be_chosen(int userId)
    {
        var host = await CreateAsync();
        var id = await host.RaiseHardwareAsync(Sam);

        var error = await Assert.ThrowsAsync<ValidationException>(() => host.Workflow.AssignAsync(Asha, Roles.Admin, id, To(userId), default));

        Assert.Equal("AssigneeId", error.Errors.Single().PropertyName);
    }

    [Fact]
    public async Task A_deactivated_assignee_cannot_be_chosen()
    {
        var host = await CreateAsync();
        var id = await host.RaiseHardwareAsync(Sam);
        (await host.Db.Users.SingleAsync(user => user.Id == Neha)).IsActive = false;
        await host.Db.SaveChangesAsync();

        await Assert.ThrowsAsync<ValidationException>(() => host.Workflow.AssignAsync(Asha, Roles.Admin, id, To(Neha), default));
    }

    [Fact]
    public async Task Choosing_the_current_assignee_is_refused_and_writes_nothing()
    {
        var host = await CreateAsync();
        var id = await host.RaiseHardwareAsync(Sam);
        host.Outbox.Sent.Clear();

        await Assert.ThrowsAsync<ValidationException>(() => host.Workflow.AssignAsync(Asha, Roles.Admin, id, To(Sam), default));

        Assert.Empty(host.Outbox.Sent);
        Assert.Empty(await host.Db.RequestHistories.Where(item => item.EventType == HistoryEventType.Assigned).ToListAsync());
    }

    [Fact]
    public async Task The_detail_offers_the_assign_action_and_the_assignee_list_to_an_admin_only()
    {
        var host = await CreateAsync();
        var id = await host.RaiseHardwareAsync(Sam);
        await host.RaiseHardwareAsync(Sam);

        var asAdmin = await host.Requests.GetByIdAsync(Asha, Roles.Admin, id, default);
        var asAssignee = await host.Requests.GetByIdAsync(Sam, Roles.Assignee, id, default);

        Assert.Contains(RequestAction.Assign, asAdmin.Actions);
        Assert.DoesNotContain(RequestAction.Assign, asAssignee.Actions);
        Assert.Empty(asAssignee.AssigneeOptions);

        Assert.Equal(new[] { "Neha Assignee", "Sam Assignee" }, asAdmin.AssigneeOptions.Select(option => option.FullName));
        var sam = asAdmin.AssigneeOptions.Single(option => option.Id == Sam);
        Assert.True(sam.IsCurrent);
        Assert.Equal(2, sam.OpenRequests);
        Assert.False(asAdmin.AssigneeOptions.Single(option => option.Id == Neha).IsCurrent);
    }

    [Fact]
    public async Task A_resolved_request_does_not_offer_the_assign_action()
    {
        var host = await CreateAsync();
        var id = await host.RaiseHardwareAsync(Sam);
        await host.StartAsync(id);
        await host.ResolveAsync(id);

        var asAdmin = await host.Requests.GetByIdAsync(Asha, Roles.Admin, id, default);

        Assert.DoesNotContain(RequestAction.Assign, asAdmin.Actions);
        Assert.Empty(asAdmin.AssigneeOptions);
    }
}
