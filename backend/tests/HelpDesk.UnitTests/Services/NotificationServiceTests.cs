using HelpDesk.Api.Common.Errors;
using HelpDesk.Api.Domain.Constants;
using HelpDesk.Api.Domain.Entities;
using HelpDesk.Api.Domain.Enums;
using HelpDesk.Api.Dtos;
using HelpDesk.Api.Services;
using HelpDesk.Api.Validators;
using Microsoft.EntityFrameworkCore;
using Xunit;
using static HelpDesk.UnitTests.Services.WorkflowTestHost;

namespace HelpDesk.UnitTests.Services;

/// <summary>The notification bell: who is told about what, and that each person can only touch their own lines.</summary>
public class NotificationServiceTests
{
    private static NotificationService Service(WorkflowTestHost host) => new(host.Db, host.Clock);

    private static Task<List<Notification>> LinesFor(WorkflowTestHost host, int userId) =>
        host.Db.Notifications.AsNoTracking().Where(item => item.UserId == userId).OrderBy(item => item.Id).ToListAsync();

    /// <summary>A Hardware request with Sam as Assignee and an empty bell for everyone, so each test sees only what it caused.</summary>
    private static async Task<int> RaiseAsync(WorkflowTestHost host)
    {
        var id = await host.RaiseHardwareAsync();
        host.Db.Notifications.RemoveRange(host.Db.Notifications);
        await host.Db.SaveChangesAsync();
        return id;
    }

    private static Task Comment(WorkflowTestHost host, int author, string role, int requestId, string body, bool internalNote = false) =>
        host.Comments.AddAsync(author, role, requestId, new AddCommentDto(body, internalNote), default);

    private static Task<RequestDetailDto> RaiseHardwareThroughTheAutomationAsync(WorkflowTestHost host) =>
        host.Requests.CreateAsync(Ravi, new CreateRequestDto("Laptop will not boot", "Black screen.", 1, "LT-0042", DeviceType.Laptop, null), default);

    [Fact]
    public async Task A_new_request_tells_its_Assignee_and_not_the_Requester_who_just_raised_it()
    {
        var host = await WorkflowTestHost.CreateAsync();
        host.Db.AssigneeSubCategories.Add(new AssigneeSubCategory { AssigneeId = Sam, SubCategoryId = 1, CreatedAt = host.Clock.GetUtcNow() });
        await host.Db.SaveChangesAsync();

        var created = await RaiseHardwareThroughTheAutomationAsync(host);

        var told = (await LinesFor(host, Sam)).Single();
        Assert.Equal("Assigned", told.Type);
        Assert.Equal("A request was assigned to you", told.Title);
        Assert.Equal(created.Reference, told.Reference);
        Assert.Equal("Laptop will not boot", told.RequestTitle);
        Assert.Equal(created.Id, told.RequestId);
        Assert.Null(told.ReadAt);
        Assert.Empty(await LinesFor(host, Ravi));
    }

    [Fact]
    public async Task A_new_request_nobody_can_take_tells_the_Admins()
    {
        var host = await WorkflowTestHost.CreateAsync();

        await RaiseHardwareThroughTheAutomationAsync(host);

        Assert.Equal("NoAssignee", Assert.Single(await LinesFor(host, Asha)).Type);
        Assert.Empty(await LinesFor(host, Ravi));
        Assert.Empty(await LinesFor(host, Sam));
    }

    [Fact]
    public async Task A_status_change_tells_the_other_people_on_the_request_and_not_the_person_who_made_it()
    {
        var host = await WorkflowTestHost.CreateAsync();
        var id = await RaiseAsync(host);

        await host.StartAsync(id);

        var requesterLines = await LinesFor(host, Ravi);
        Assert.Equal("StatusChanged", Assert.Single(requesterLines).Type);
        Assert.Empty(await LinesFor(host, Sam));
    }

    [Fact]
    public async Task When_an_Admin_changes_the_status_both_the_Requester_and_the_Assignee_are_told()
    {
        var host = await WorkflowTestHost.CreateAsync();
        var id = await RaiseAsync(host);

        await host.StartAsync(id, Asha, Roles.Admin);

        Assert.Single(await LinesFor(host, Ravi));
        Assert.Single(await LinesFor(host, Sam));
        Assert.Empty(await LinesFor(host, Asha));
    }

    [Fact]
    public async Task A_resolution_tells_the_Requester_with_the_resolution_in_the_text()
    {
        var host = await WorkflowTestHost.CreateAsync();
        var id = await RaiseAsync(host);
        await host.StartAsync(id);

        await host.ResolveAsync(id);

        var resolved = (await LinesFor(host, Ravi)).Last();
        Assert.Equal("Your request was resolved", resolved.Title);
    }

    [Fact]
    public async Task A_reassignment_tells_the_new_Assignee_and_the_Requester()
    {
        var host = await WorkflowTestHost.CreateAsync();
        var id = await RaiseAsync(host);

        await host.Workflow.AssignAsync(Asha, Roles.Admin, id, new AssignRequestDto(Neha, null), default);

        Assert.Equal("A request was assigned to you", Assert.Single(await LinesFor(host, Neha)).Title);
        Assert.Equal("Your request was assigned", Assert.Single(await LinesFor(host, Ravi)).Title);
        Assert.Empty(await LinesFor(host, Asha));
    }

    [Fact]
    public async Task A_reply_from_the_Requester_tells_the_Assignee_and_a_comment_from_support_tells_the_Requester()
    {
        var host = await WorkflowTestHost.CreateAsync();
        var id = await RaiseAsync(host);

        await Comment(host, Ravi, Roles.Requester, id, "Any news?");
        var toAssignee = Assert.Single(await LinesFor(host, Sam));
        Assert.Equal("CommentAdded", toAssignee.Type);
        Assert.Equal("Ravi Requester replied", toAssignee.Title);
        Assert.Equal("Any news?", toAssignee.Body);
        Assert.Empty(await LinesFor(host, Ravi));

        await Comment(host, Sam, Roles.Assignee, id, "Looking at it now.");
        var toRequester = Assert.Single(await LinesFor(host, Ravi));
        Assert.Equal("Sam Assignee commented", toRequester.Title);
        Assert.Single(await LinesFor(host, Sam));
    }

    [Fact]
    public async Task An_Admin_comment_tells_both_the_Requester_and_the_Assignee()
    {
        var host = await WorkflowTestHost.CreateAsync();
        var id = await RaiseAsync(host);

        await Comment(host, Asha, Roles.Admin, id, "I am on this too.");

        Assert.Single(await LinesFor(host, Ravi));
        Assert.Single(await LinesFor(host, Sam));
    }

    [Fact]
    public async Task An_internal_note_never_reaches_the_Requester_and_tells_the_Assignee_only_when_someone_else_wrote_it()
    {
        var host = await WorkflowTestHost.CreateAsync();
        var id = await RaiseAsync(host);

        await Comment(host, Sam, Roles.Assignee, id, "Note to self: ask for the asset tag.", internalNote: true);
        Assert.Empty(await LinesFor(host, Ravi));
        Assert.Empty(await LinesFor(host, Sam));

        await Comment(host, Asha, Roles.Admin, id, "Check the warranty first.", internalNote: true);
        var note = Assert.Single(await LinesFor(host, Sam));
        Assert.Equal("Asha Admin added an internal note", note.Title);
        Assert.Empty(await LinesFor(host, Ravi));
    }

    [Fact]
    public async Task An_approval_asks_the_approver_and_its_decision_tells_the_Requester()
    {
        var host = await WorkflowTestHost.CreateAsync();
        var created = await host.RaiseVpnAsync();

        var asked = Assert.Single(await LinesFor(host, Meera));
        Assert.Equal("ApprovalRequested", asked.Type);
        Assert.Equal("A request is waiting for your decision", asked.Title);
        Assert.Empty(await LinesFor(host, Ravi));

        await host.Approvals.ApproveAsync(Meera, Roles.Requester, created.Id, new ApproveRequestDto("Fine.", null), default);

        Assert.Equal("Your request was approved", Assert.Single(await LinesFor(host, Ravi)).Title);
        Assert.Single(await LinesFor(host, Meera));
    }

    [Fact]
    public async Task A_request_that_needs_an_Admin_asks_every_Admin_except_a_Requester_who_is_an_Admin()
    {
        var host = await WorkflowTestHost.CreateAsync();

        await host.RaiseVpnAsync(Priya);

        Assert.Equal("ApprovalRequested", Assert.Single(await LinesFor(host, Asha)).Type);
        Assert.Empty(await LinesFor(host, Priya));
    }

    [Fact]
    public async Task A_person_who_cannot_sign_in_gets_no_line()
    {
        var host = await WorkflowTestHost.CreateAsync();
        var id = await RaiseAsync(host);
        (await host.Db.Users.SingleAsync(user => user.Id == Ravi)).IsActive = false;
        await host.Db.SaveChangesAsync();

        await host.StartAsync(id);

        Assert.Empty(await LinesFor(host, Ravi));
    }

    [Fact]
    public async Task The_list_shows_the_newest_first_pages_and_can_show_only_unread()
    {
        var host = await WorkflowTestHost.CreateAsync();
        var id = await RaiseAsync(host);
        await host.StartAsync(id);
        host.Clock.Advance(TimeSpan.FromMinutes(1));
        await Comment(host, Sam, Roles.Assignee, id, "Working on it.");
        host.Clock.Advance(TimeSpan.FromMinutes(1));
        await host.ResolveAsync(id);
        var sut = Service(host);

        var all = await sut.ListAsync(Ravi, new NotificationListQuery { PageSize = 10 }, default);
        Assert.Equal(3, all.TotalCount);
        Assert.Equal(["Your request was resolved", "Sam Assignee commented", "The status of a request changed"], all.Items.Select(item => item.Title));
        Assert.All(all.Items, item => Assert.False(item.IsRead));

        await sut.MarkReadAsync(Ravi, all.Items[0].Id, default);
        var unread = await sut.ListAsync(Ravi, new NotificationListQuery { PageSize = 10, UnreadOnly = true }, default);
        Assert.Equal(2, unread.TotalCount);

        var second = await sut.ListAsync(Ravi, new NotificationListQuery { PageSize = 10, Page = 2 }, default);
        Assert.Empty(second.Items);
        Assert.Equal(3, second.TotalCount);
    }

    [Fact]
    public async Task The_unread_count_goes_down_when_a_line_is_read_and_reading_it_again_changes_nothing()
    {
        var host = await WorkflowTestHost.CreateAsync();
        var id = await RaiseAsync(host);
        await host.StartAsync(id);
        await Comment(host, Sam, Roles.Assignee, id, "Working on it.");
        var sut = Service(host);
        Assert.Equal(2, (await sut.GetUnreadCountAsync(Ravi, default)).Count);

        var first = (await LinesFor(host, Ravi)).First();
        await sut.MarkReadAsync(Ravi, first.Id, default);
        var readAt = (await host.Db.Notifications.AsNoTracking().SingleAsync(item => item.Id == first.Id)).ReadAt;
        host.Clock.Advance(TimeSpan.FromHours(1));
        await sut.MarkReadAsync(Ravi, first.Id, default);

        Assert.Equal(1, (await sut.GetUnreadCountAsync(Ravi, default)).Count);
        Assert.Equal(readAt, (await host.Db.Notifications.AsNoTracking().SingleAsync(item => item.Id == first.Id)).ReadAt);
    }

    [Fact]
    public async Task Nobody_can_read_or_mark_another_persons_line()
    {
        var host = await WorkflowTestHost.CreateAsync();
        var id = await RaiseAsync(host);
        await host.StartAsync(id);
        var ravisLine = (await LinesFor(host, Ravi)).Single();
        var sut = Service(host);

        await Assert.ThrowsAsync<NotFoundException>(() => sut.MarkReadAsync(Priya, ravisLine.Id, default));
        await Assert.ThrowsAsync<NotFoundException>(() => sut.MarkReadAsync(Ravi, 999_999, default));
        Assert.Empty((await sut.ListAsync(Priya, new NotificationListQuery(), default)).Items);
        Assert.Equal(0, (await sut.GetUnreadCountAsync(Priya, default)).Count);
        Assert.Null((await host.Db.Notifications.AsNoTracking().SingleAsync(item => item.Id == ravisLine.Id)).ReadAt);
    }

    [Fact]
    public async Task Mark_all_read_touches_only_the_callers_unread_lines_and_says_how_many()
    {
        var host = await WorkflowTestHost.CreateAsync();
        var id = await RaiseAsync(host);
        await host.StartAsync(id);
        await Comment(host, Sam, Roles.Assignee, id, "Working on it.");
        await Comment(host, Ravi, Roles.Requester, id, "Thanks.");
        var sut = Service(host);

        var result = await sut.MarkAllReadAsync(Ravi, default);

        Assert.Equal(2, result.Marked);
        Assert.Equal(0, (await sut.GetUnreadCountAsync(Ravi, default)).Count);
        Assert.Equal(1, (await sut.GetUnreadCountAsync(Sam, default)).Count);
        Assert.Equal(0, (await sut.MarkAllReadAsync(Ravi, default)).Marked);
    }

    [Fact]
    public async Task Long_text_is_cut_to_fit_the_columns()
    {
        var host = await WorkflowTestHost.CreateAsync();
        var id = await RaiseAsync(host);

        await Comment(host, Ravi, Roles.Requester, id, new string('a', 1500));

        var body = Assert.Single(await LinesFor(host, Sam)).Body!;
        Assert.True(body.Length <= 200);
        Assert.EndsWith("…", body);
    }
}

public class NotificationListQueryValidatorTests
{
    private readonly NotificationListQueryValidator _validator = new();

    [Fact]
    public void The_defaults_are_valid() => Assert.True(_validator.Validate(new NotificationListQuery()).IsValid);

    [Theory]
    [InlineData(0, 20)]
    [InlineData(1, 25)]
    public void A_bad_page_or_page_size_is_refused(int page, int pageSize) =>
        Assert.False(_validator.Validate(new NotificationListQuery { Page = page, PageSize = pageSize }).IsValid);
}
