using HelpDesk.Api.Domain.Entities;
using HelpDesk.Api.Domain.Enums;
using HelpDesk.Api.Dtos;
using HelpDesk.Api.Services;
using Microsoft.EntityFrameworkCore;
using Xunit;
using static HelpDesk.UnitTests.Services.WorkflowTestHost;

namespace HelpDesk.UnitTests.Services;

public class AssignmentServiceTests
{
    private const int Hardware = 1;
    private const int AccountAccess = 5;

    private static CreateRequestDto HardwareRequest(string title = "Laptop will not boot") =>
        new(title, "It shows a black screen after the update.", Hardware, "LT-0042", DeviceType.Laptop, null);

    private static async Task LinkAsync(WorkflowTestHost host, int assigneeId, int subCategoryId = Hardware)
    {
        host.Db.AssigneeSubCategories.Add(new AssigneeSubCategory { AssigneeId = assigneeId, SubCategoryId = subCategoryId, CreatedAt = host.Clock.GetUtcNow() });
        await host.Db.SaveChangesAsync();
    }

    private static async Task<RequestDetailDto> RaiseAsync(WorkflowTestHost host, string title = "Laptop will not boot") =>
        await host.Requests.CreateAsync(Ravi, HardwareRequest(title), default);

    [Fact]
    public async Task A_new_request_goes_to_the_available_linked_assignee_and_is_recorded()
    {
        var host = await CreateAsync();
        await LinkAsync(host, Sam);

        var created = await RaiseAsync(host);

        Assert.Equal("Sam Assignee", created.AssigneeName);
        Assert.Equal(RequestStatus.New, created.Status);

        var request = await host.Db.Requests.SingleAsync();
        Assert.Equal(host.Clock.GetUtcNow(), request.AssignedAt);
        Assert.Equal(host.Clock.GetUtcNow(), (await host.Db.Users.SingleAsync(user => user.Id == Sam)).LastAssignedAt);

        var history = await host.Db.RequestHistories.SingleAsync(item => item.EventType == HistoryEventType.Assigned);
        Assert.Equal("Sam Assignee", history.NewValue);
        Assert.Null(history.ActorUserId);
    }

    [Fact]
    public async Task The_assignee_with_the_fewest_open_requests_gets_the_next_one()
    {
        var host = await CreateAsync();
        await LinkAsync(host, Sam);
        await LinkAsync(host, Neha);
        var first = await RaiseAsync(host, "First request");
        var second = await RaiseAsync(host, "Second request");

        // Sam resolves nothing; Neha is busier after two extra open requests, so Sam is next.
        host.Db.Requests.Add(OpenRequestFor(Neha, host));
        host.Db.Requests.Add(OpenRequestFor(Neha, host));
        await host.Db.SaveChangesAsync();
        var third = await RaiseAsync(host, "Third request");

        Assert.NotEqual(first.AssigneeName, second.AssigneeName);
        Assert.Equal("Sam Assignee", third.AssigneeName);
    }

    [Fact]
    public async Task Equal_workloads_go_to_the_assignee_assigned_least_recently()
    {
        var host = await CreateAsync();
        await LinkAsync(host, Sam);
        await LinkAsync(host, Neha);
        (await host.Db.Users.SingleAsync(user => user.Id == Sam)).LastAssignedAt = host.Clock.GetUtcNow().AddHours(-1);
        (await host.Db.Users.SingleAsync(user => user.Id == Neha)).LastAssignedAt = host.Clock.GetUtcNow().AddHours(-5);
        await host.Db.SaveChangesAsync();

        var created = await RaiseAsync(host);

        Assert.Equal("Neha Assignee", created.AssigneeName);
    }

    [Fact]
    public async Task An_assignee_who_was_never_assigned_comes_before_one_who_was()
    {
        var host = await CreateAsync();
        await LinkAsync(host, Sam);
        await LinkAsync(host, Neha);
        (await host.Db.Users.SingleAsync(user => user.Id == Sam)).LastAssignedAt = host.Clock.GetUtcNow().AddDays(-30);
        await host.Db.SaveChangesAsync();

        var created = await RaiseAsync(host);

        Assert.Equal("Neha Assignee", created.AssigneeName);
    }

    [Fact]
    public async Task Resolved_requests_do_not_count_as_workload()
    {
        var host = await CreateAsync();
        await LinkAsync(host, Sam);
        await LinkAsync(host, Neha);
        for (var count = 0; count < 3; count++)
        {
            var done = OpenRequestFor(Sam, host);
            done.Status = RequestStatus.Resolved;
            done.ResolutionType = ResolutionType.Completed;
            done.ResolvedAt = host.Clock.GetUtcNow();
            host.Db.Requests.Add(done);
        }

        host.Db.Requests.Add(OpenRequestFor(Neha, host));
        await host.Db.SaveChangesAsync();

        var created = await RaiseAsync(host);

        Assert.Equal("Sam Assignee", created.AssigneeName);
    }

    [Fact]
    public async Task Unavailable_inactive_unlinked_and_non_assignee_users_are_skipped()
    {
        var host = await CreateAsync();
        await LinkAsync(host, Sam);
        await LinkAsync(host, Neha);
        await LinkAsync(host, Ravi);
        await LinkAsync(host, Asha);
        (await host.Db.Users.SingleAsync(user => user.Id == Sam)).IsAvailable = false;
        (await host.Db.Users.SingleAsync(user => user.Id == Neha)).IsActive = false;
        await host.Db.SaveChangesAsync();

        var created = await RaiseAsync(host);

        Assert.Null(created.AssigneeName);
    }

    [Fact]
    public async Task An_assignee_linked_to_another_sub_category_is_not_a_candidate()
    {
        var host = await CreateAsync();
        await LinkAsync(host, Sam, subCategoryId: 3);

        var created = await RaiseAsync(host);

        Assert.Null(created.AssigneeName);
    }

    [Fact]
    public async Task With_nobody_available_the_request_is_still_saved_new_and_unassigned()
    {
        var host = await CreateAsync();

        var created = await RaiseAsync(host);

        Assert.Equal(RequestStatus.New, created.Status);
        Assert.Null(created.AssigneeName);
        Assert.Single(host.Db.Requests);
        Assert.Empty(host.Db.RequestHistories.Where(item => item.EventType == HistoryEventType.Assigned));
    }

    [Fact]
    public async Task A_request_that_needs_approval_is_not_assigned_until_it_is_approved()
    {
        var host = await CreateAsync();
        await LinkAsync(host, Sam, AccountAccess);

        var created = await host.Requests.CreateAsync(
            Ravi,
            new CreateRequestDto("Need the finance share", "I need access to the shared finance folder.", AccountAccess, null, null, "Finance share"),
            default);

        Assert.Null(created.AssigneeName);
    }

    [Fact]
    public async Task Requests_are_shared_out_evenly_between_two_assignees()
    {
        var host = await CreateAsync();
        await LinkAsync(host, Sam);
        await LinkAsync(host, Neha);

        var names = new List<string?>();
        for (var count = 1; count <= 6; count++)
        {
            names.Add((await RaiseAsync(host, $"Request number {count}")).AssigneeName);
        }

        Assert.Equal(3, names.Count(name => name == "Sam Assignee"));
        Assert.Equal(3, names.Count(name => name == "Neha Assignee"));
    }

    private static Request OpenRequestFor(int assigneeId, WorkflowTestHost host) => new()
    {
        Title = "Existing work",
        Description = "Existing work for the workload count.",
        SubCategoryId = Hardware,
        RequesterId = Priya,
        AssigneeId = assigneeId,
        Priority = Priority.Medium,
        Status = RequestStatus.InProgress,
        SlaTargetMinutes = 1440,
        CreatedAt = host.Clock.GetUtcNow(),
        UpdatedAt = host.Clock.GetUtcNow(),
    };
}
