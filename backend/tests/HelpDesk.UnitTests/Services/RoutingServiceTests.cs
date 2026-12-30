using FluentValidation;
using HelpDesk.Api.Domain.Entities;
using HelpDesk.Api.Dtos;
using HelpDesk.Api.Services;
using HelpDesk.Api.Validators;
using Microsoft.EntityFrameworkCore;
using Xunit;
using static HelpDesk.UnitTests.Services.WorkflowTestHost;

namespace HelpDesk.UnitTests.Services;

public class RoutingServiceTests
{
    private const int Hardware = 1;
    private const int Software = 2;

    private static async Task<(RoutingService Sut, WorkflowTestHost Host)> CreateWithLinksAsync()
    {
        var host = await WorkflowTestHost.CreateAsync();
        host.Db.AssigneeSubCategories.Add(new AssigneeSubCategory { AssigneeId = Sam, SubCategoryId = Hardware, CreatedAt = host.Clock.GetUtcNow() });
        await host.Db.SaveChangesAsync();
        return (new RoutingService(host.Db, host.Clock), host);
    }

    [Fact]
    public async Task The_screen_lists_every_assignee_with_workload_availability_and_links_and_every_active_sub_category()
    {
        var (sut, host) = await CreateWithLinksAsync();
        await host.RaiseHardwareAsync(Sam);

        var routing = await sut.GetAsync(default);

        Assert.Equal(new[] { "Neha Assignee", "Sam Assignee" }, routing.Assignees.Select(item => item.FullName));
        var sam = routing.Assignees.Single(item => item.Id == Sam);
        Assert.Equal(1, sam.OpenRequests);
        Assert.True(sam.IsAvailable);
        Assert.Equal(new[] { Hardware }, sam.SubCategoryIds);
        Assert.Empty(routing.Assignees.Single(item => item.Id == Neha).SubCategoryIds);
        Assert.Equal(9, routing.SubCategories.Count);
        Assert.Contains(routing.SubCategories, item => item.Name == "Hardware");
    }

    [Fact]
    public async Task Saving_changes_availability_and_adds_and_removes_links_in_one_step()
    {
        var (sut, host) = await CreateWithLinksAsync();

        var routing = await sut.SaveAsync(
            new SaveRoutingDto(
            [
                new RoutingChangeDto(Sam, false, [Software]),
                new RoutingChangeDto(Neha, true, [Hardware, Software]),
            ]),
            default);

        var sam = routing.Assignees.Single(item => item.Id == Sam);
        Assert.False(sam.IsAvailable);
        Assert.Equal(new[] { Software }, sam.SubCategoryIds);
        Assert.Equal(new[] { Hardware, Software }, routing.Assignees.Single(item => item.Id == Neha).SubCategoryIds);
        Assert.Equal(3, await host.Db.AssigneeSubCategories.CountAsync());
        Assert.Equal(host.Clock.GetUtcNow(), (await host.Db.Users.SingleAsync(user => user.Id == Sam)).UpdatedAt);
    }

    [Fact]
    public async Task An_assignee_who_is_not_listed_is_left_alone()
    {
        var (sut, host) = await CreateWithLinksAsync();

        await sut.SaveAsync(new SaveRoutingDto([new RoutingChangeDto(Neha, false, [])]), default);

        Assert.True((await host.Db.Users.SingleAsync(user => user.Id == Sam)).IsAvailable);
        Assert.Single(await host.Db.AssigneeSubCategories.Where(link => link.AssigneeId == Sam).ToListAsync());
    }

    [Fact]
    public async Task An_unavailable_assignee_gets_no_automatic_assignment_but_keeps_current_requests()
    {
        var (sut, host) = await CreateWithLinksAsync();
        var existing = await host.RaiseHardwareAsync(Sam);

        await sut.SaveAsync(new SaveRoutingDto([new RoutingChangeDto(Sam, false, [Hardware])]), default);
        var created = await host.Requests.CreateAsync(
            Ravi,
            new CreateRequestDto("Another laptop", "It will not charge at all.", Hardware, "LT-0043", HelpDesk.Api.Domain.Enums.DeviceType.Laptop, null),
            default);

        Assert.Null(created.AssigneeName);
        Assert.Equal("Sam Assignee", (await host.Requests.GetByIdAsync(Asha, HelpDesk.Api.Domain.Constants.Roles.Admin, existing, default)).AssigneeName);
    }

    [Fact]
    public async Task A_part_that_is_left_out_stays_as_it_is()
    {
        var (sut, _) = await CreateWithLinksAsync();

        await sut.SaveAsync(new SaveRoutingDto([new RoutingChangeDto(Sam, IsAvailable: false)]), default);
        var afterAvailability = (await sut.GetAsync(default)).Assignees.Single(item => item.Id == Sam);
        await sut.SaveAsync(new SaveRoutingDto([new RoutingChangeDto(Sam, SubCategoryIds: [Software])]), default);
        var afterLinks = (await sut.GetAsync(default)).Assignees.Single(item => item.Id == Sam);

        Assert.False(afterAvailability.IsAvailable);
        Assert.Equal(new[] { Hardware }, afterAvailability.SubCategoryIds);
        Assert.False(afterLinks.IsAvailable);
        Assert.Equal(new[] { Software }, afterLinks.SubCategoryIds);
    }

    [Fact]
    public async Task The_link_to_an_inactive_sub_category_is_kept_although_the_screen_does_not_show_it()
    {
        var (sut, host) = await CreateWithLinksAsync();
        (await host.Db.SubCategories.SingleAsync(item => item.Id == Hardware)).IsActive = false;
        await host.Db.SaveChangesAsync();

        var routing = await sut.SaveAsync(new SaveRoutingDto([new RoutingChangeDto(Sam, SubCategoryIds: [Software])]), default);

        Assert.Equal(new[] { Software }, routing.Assignees.Single(item => item.Id == Sam).SubCategoryIds);
        Assert.Equal(new[] { Hardware, Software }, await host.Db.AssigneeSubCategories.Where(link => link.AssigneeId == Sam).Select(link => link.SubCategoryId).Order().ToListAsync());
    }

    [Theory]
    [InlineData(null, false, false)]
    [InlineData(true, false, true)]
    [InlineData(null, true, true)]
    public void A_change_has_to_say_what_changes(bool? isAvailable, bool withLinks, bool valid)
    {
        var dto = new SaveRoutingDto([new RoutingChangeDto(Sam, isAvailable, withLinks ? [] : null)]);

        Assert.Equal(valid, new SaveRoutingDtoValidator().Validate(dto).IsValid);
    }

    [Theory]
    [InlineData(Ravi)]
    [InlineData(Asha)]
    [InlineData(9999)]
    public async Task Only_assignees_can_be_saved(int userId)
    {
        var (sut, _) = await CreateWithLinksAsync();

        await Assert.ThrowsAsync<ValidationException>(() => sut.SaveAsync(new SaveRoutingDto([new RoutingChangeDto(userId, true, [])]), default));
    }

    [Fact]
    public async Task An_unknown_sub_category_or_a_repeated_assignee_is_refused_and_nothing_is_saved()
    {
        var (sut, host) = await CreateWithLinksAsync();

        await Assert.ThrowsAsync<ValidationException>(() => sut.SaveAsync(new SaveRoutingDto([new RoutingChangeDto(Sam, false, [999])]), default));
        await Assert.ThrowsAsync<ValidationException>(() => sut.SaveAsync(
            new SaveRoutingDto([new RoutingChangeDto(Sam, false, []), new RoutingChangeDto(Sam, true, [])]),
            default));

        Assert.True((await host.Db.Users.SingleAsync(user => user.Id == Sam)).IsAvailable);
        Assert.Single(await host.Db.AssigneeSubCategories.ToListAsync());
    }
}
