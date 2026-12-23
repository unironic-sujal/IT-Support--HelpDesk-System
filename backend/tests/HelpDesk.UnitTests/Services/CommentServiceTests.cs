using HelpDesk.Api.Common.Errors;
using HelpDesk.Api.Domain.Constants;
using HelpDesk.Api.Domain.Enums;
using HelpDesk.Api.Dtos;
using Xunit;
using static HelpDesk.UnitTests.Services.WorkflowTestHost;

namespace HelpDesk.UnitTests.Services;

public class CommentServiceTests
{
    [Fact]
    public async Task A_comment_is_saved_with_author_role_and_time_and_trimmed()
    {
        var host = await CreateAsync();
        var id = await host.RaiseHardwareAsync();

        var comment = await host.Comments.AddAsync(Ravi, Roles.Requester, id, new AddCommentDto("  It is a Dell.  ", false), default);

        Assert.Equal("It is a Dell.", comment.Body);
        Assert.Equal("Ravi Requester", comment.AuthorName);
        Assert.Equal(Roles.Requester, comment.AuthorRole);
        Assert.Equal(host.Clock.GetUtcNow(), comment.CreatedAt);
        Assert.False(comment.IsInternal);
    }

    [Fact]
    public async Task Comments_come_back_in_time_order_with_markup_kept_as_plain_text()
    {
        var host = await CreateAsync();
        var id = await host.RaiseHardwareAsync();
        await host.Comments.AddAsync(Ravi, Roles.Requester, id, new AddCommentDto("<script>alert(1)</script>", false), default);
        host.Clock.Advance(TimeSpan.FromMinutes(5));
        await host.Comments.AddAsync(Sam, Roles.Assignee, id, new AddCommentDto("Looking now.", false), default);

        var list = await host.Comments.ListAsync(Ravi, Roles.Requester, id, default);

        Assert.Equal(new[] { "<script>alert(1)</script>", "Looking now." }, list.Select(item => item.Body));
        Assert.Equal(new[] { Roles.Requester, Roles.Assignee }, list.Select(item => item.AuthorRole));
    }

    [Fact]
    public async Task Internal_notes_are_hidden_from_the_requester_and_shown_to_staff()
    {
        var host = await CreateAsync();
        var id = await host.RaiseHardwareAsync();
        await host.Comments.AddAsync(Sam, Roles.Assignee, id, new AddCommentDto("Do not tell Ravi the cause.", true), default);
        await host.Comments.AddAsync(Sam, Roles.Assignee, id, new AddCommentDto("Working on it.", false), default);

        var forRequester = await host.Comments.ListAsync(Ravi, Roles.Requester, id, default);
        var forAssignee = await host.Comments.ListAsync(Sam, Roles.Assignee, id, default);
        var forAdmin = await host.Comments.ListAsync(Asha, Roles.Admin, id, default);

        Assert.Equal(new[] { "Working on it." }, forRequester.Select(item => item.Body));
        Assert.Equal(2, forAssignee.Count);
        Assert.Equal(2, forAdmin.Count);
        Assert.Contains(forAssignee, item => item.IsInternal);
    }

    [Fact]
    public async Task A_reply_is_listed_as_a_reply_and_the_words_of_a_hold_as_the_hold_they_came_with()
    {
        var host = await CreateAsync();
        var id = await host.RaiseHardwareAsync();
        await host.StartAsync(id);
        await host.Workflow.ChangeStatusAsync(
            Sam,
            Roles.Assignee,
            id,
            new ChangeStatusDto(RequestStatus.BlockedWaitingForApproval, HoldReason.Information, "Which laptop is it?", null),
            default);
        host.Clock.Advance(TimeSpan.FromMinutes(5));
        await host.Comments.AddAsync(Ravi, Roles.Requester, id, new AddCommentDto("The Dell.", false), default);

        var list = await host.Comments.ListAsync(Ravi, Roles.Requester, id, default);

        Assert.Equal(new[] { CommentKind.OnHold, CommentKind.Reply }, list.Select(item => item.Kind));
        Assert.Equal(HoldReason.Information, list[0].HoldReason);
        Assert.Null(list[1].HoldReason);
    }

    [Fact]
    public async Task What_a_person_posts_is_a_reply_whether_it_is_public_or_an_internal_note()
    {
        var host = await CreateAsync();
        var id = await host.RaiseHardwareAsync();

        var reply = await host.Comments.AddAsync(Ravi, Roles.Requester, id, new AddCommentDto("It is a Dell.", false), default);
        var note = await host.Comments.AddAsync(Sam, Roles.Assignee, id, new AddCommentDto("Probably the battery.", true), default);

        Assert.Equal(CommentKind.Reply, reply.Kind);
        Assert.Equal(CommentKind.Reply, note.Kind);
        Assert.Null(reply.HoldReason);
        Assert.Null(note.HoldReason);
    }

    [Fact]
    public async Task A_requester_cannot_write_an_internal_note()
    {
        var host = await CreateAsync();
        var id = await host.RaiseHardwareAsync();

        await Assert.ThrowsAsync<ForbiddenException>(() =>
            host.Comments.AddAsync(Ravi, Roles.Requester, id, new AddCommentDto("Secret.", true), default));
    }

    [Fact]
    public async Task Nobody_outside_the_request_can_read_or_write_comments()
    {
        var host = await CreateAsync();
        var id = await host.RaiseHardwareAsync();

        await Assert.ThrowsAsync<NotFoundException>(() => host.Comments.ListAsync(Priya, Roles.Requester, id, default));
        await Assert.ThrowsAsync<NotFoundException>(() => host.Comments.ListAsync(Neha, Roles.Assignee, id, default));
        await Assert.ThrowsAsync<NotFoundException>(() =>
            host.Comments.AddAsync(Neha, Roles.Assignee, id, new AddCommentDto("Hello", false), default));
        await Assert.ThrowsAsync<NotFoundException>(() => host.Comments.ListAsync(Ravi, Roles.Requester, 9999, default));
    }

    [Fact]
    public async Task A_requester_comment_on_a_resolved_request_does_not_change_its_status()
    {
        var host = await CreateAsync();
        var id = await host.RaiseHardwareAsync();
        await host.StartAsync(id);
        await host.ResolveAsync(id);

        await host.Comments.AddAsync(Ravi, Roles.Requester, id, new AddCommentDto("Thanks, still slow though.", false), default);

        var detail = await host.Requests.GetByIdAsync(Ravi, Roles.Requester, id, default);
        Assert.Equal(HelpDesk.Api.Domain.Enums.RequestStatus.Resolved, detail.Status);
    }
}
