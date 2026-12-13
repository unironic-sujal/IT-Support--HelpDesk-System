using HelpDesk.Api.Common.Errors;
using HelpDesk.Api.Domain.Entities;
using HelpDesk.Api.Domain.Enums;
using HelpDesk.Api.Dtos;
using HelpDesk.Api.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Xunit;
using static HelpDesk.UnitTests.Services.WorkflowTestHost;

namespace HelpDesk.UnitTests.Services;

public class CatalogAdminServiceTests
{
    private const int Hardware = 1;
    private const int Outage = 4;

    private static async Task<(CatalogAdminService Sut, WorkflowTestHost Host)> CreateAsync()
    {
        var host = await WorkflowTestHost.CreateAsync();
        var settings = new Mock<ISettingsService>();
        settings
            .Setup(s => s.GetSlaTargetMinutes(It.IsAny<Priority>()))
            .Returns((Priority priority) => priority switch
            {
                Priority.Critical => 240,
                Priority.High => 480,
                Priority.Medium => 1440,
                _ => 4320,
            });
        return (new CatalogAdminService(host.Db, settings.Object, host.Clock, NullLogger<CatalogAdminService>.Instance), host);
    }

    private static SaveSubCategoryDto Form(
        string name = "Software Licences",
        Priority defaultPriority = Priority.Medium,
        Priority minimumPriority = Priority.Low,
        bool isActive = true,
        bool isOutage = false) =>
        new(name, "Licence keys, renewals and seat changes.", defaultPriority, minimumPriority, false, FieldRule.Optional, FieldRule.Hidden, false, false, isOutage, isActive);

    private static SaveSubCategoryDto FormOf(AdminSubCategoryDto item) =>
        new(
            item.Name,
            item.Description,
            item.DefaultPriority,
            item.MinimumPriority,
            item.RequiresApproval,
            item.AssetTagRule,
            item.DeviceTypeRule,
            item.RequiresTargetSystem,
            item.RequiresVpnDetails,
            item.IsOutage,
            item.IsActive);

    [Fact]
    public async Task The_list_shows_every_sub_category_with_its_request_counts_even_inactive_ones()
    {
        var (sut, host) = await CreateAsync();
        var requestId = await host.RaiseHardwareAsync();
        await host.StartAsync(requestId);
        await host.ResolveAsync(requestId);
        await host.RaiseHardwareAsync();
        var printer = await host.Db.SubCategories.SingleAsync(item => item.Id == 9);
        printer.IsActive = false;
        await host.Db.SaveChangesAsync();

        var list = await sut.ListSubCategoriesAsync(default);

        Assert.Equal(9, list.Count);
        var hardware = list.Single(item => item.Id == Hardware);
        Assert.Equal(2, hardware.RequestCount);
        Assert.Equal(1, hardware.OpenRequestCount);
        Assert.Equal(1440, hardware.SlaTargetMinutes);
        Assert.False(list.Single(item => item.Id == 9).IsActive);
        Assert.Equal(Enumerable.Range(1, 9), list.Select(item => item.Id));
    }

    [Fact]
    public async Task Creating_a_sub_category_adds_it_to_the_end_and_writes_an_audit_entry()
    {
        var (sut, host) = await CreateAsync();

        var created = await sut.CreateSubCategoryAsync(Asha, Form("  Software Licences  "), default);

        Assert.Equal("Software Licences", created.Name);
        Assert.True(created.IsActive);
        Assert.Equal(10, created.SortOrder);
        Assert.Equal(0, created.RequestCount);
        var entry = await host.Db.AuditEntries.SingleAsync();
        Assert.Equal(AuditActions.SubCategoryCreated, entry.Action);
        Assert.Equal(AuditActions.SubCategorySubject, entry.SubjectType);
        Assert.Equal(created.Id, entry.SubjectId);
        Assert.Equal(Asha, entry.ActorId);
        Assert.Null(entry.TargetUserId);
    }

    [Theory]
    [InlineData("Hardware")]
    [InlineData("  hardware ")]
    [InlineData("HARDWARE")]
    public async Task A_name_that_is_already_taken_is_refused_on_the_name_field_whatever_its_case(string name)
    {
        var (sut, _) = await CreateAsync();

        var failure = await Assert.ThrowsAsync<ConflictException>(() => sut.CreateSubCategoryAsync(Asha, Form(name), default));

        Assert.Equal("name", failure.Field);
    }

    [Fact]
    public async Task A_sub_category_can_keep_its_own_name_when_it_is_edited()
    {
        var (sut, _) = await CreateAsync();
        var hardware = (await sut.ListSubCategoriesAsync(default)).Single(item => item.Id == Hardware);

        var saved = await sut.UpdateSubCategoryAsync(Asha, Hardware, FormOf(hardware) with { Description = "A new description." }, default);

        Assert.Equal("A new description.", saved.Description);
    }

    [Fact]
    public async Task Renaming_onto_another_sub_category_is_refused()
    {
        var (sut, _) = await CreateAsync();
        var hardware = (await sut.ListSubCategoriesAsync(default)).Single(item => item.Id == Hardware);

        var failure = await Assert.ThrowsAsync<ConflictException>(
            () => sut.UpdateSubCategoryAsync(Asha, Hardware, FormOf(hardware) with { Name = "Software Installation" }, default));

        Assert.Equal("name", failure.Field);
    }

    [Fact]
    public async Task Changing_the_default_priority_reaches_new_requests_only()
    {
        var (sut, host) = await CreateAsync();
        var existing = await host.RaiseHardwareAsync();
        var hardware = (await sut.ListSubCategoriesAsync(default)).Single(item => item.Id == Hardware);

        var saved = await sut.UpdateSubCategoryAsync(Asha, Hardware, FormOf(hardware) with { DefaultPriority = Priority.High }, default);
        var fresh = await host.RaiseHardwareAsync();

        Assert.Equal(Priority.High, saved.DefaultPriority);
        Assert.Equal(480, saved.SlaTargetMinutes);
        Assert.Equal(Priority.Medium, (await host.Db.Requests.SingleAsync(request => request.Id == existing)).Priority);
        Assert.Equal(Priority.High, (await host.Db.Requests.SingleAsync(request => request.Id == fresh)).Priority);
    }

    [Fact]
    public async Task An_edit_writes_one_audit_line_that_names_what_changed()
    {
        var (sut, host) = await CreateAsync();
        var hardware = (await sut.ListSubCategoriesAsync(default)).Single(item => item.Id == Hardware);

        await sut.UpdateSubCategoryAsync(Asha, Hardware, FormOf(hardware) with { DefaultPriority = Priority.High, RequiresApproval = true }, default);

        var entry = await host.Db.AuditEntries.SingleAsync();
        Assert.Equal(AuditActions.SubCategoryUpdated, entry.Action);
        Assert.Contains("default priority Medium to High", entry.Detail);
        Assert.Contains("approval no to yes", entry.Detail);
        Assert.StartsWith("Hardware:", entry.Detail);
    }

    [Fact]
    public async Task Saving_without_changes_writes_no_audit_line()
    {
        var (sut, host) = await CreateAsync();
        var hardware = (await sut.ListSubCategoriesAsync(default)).Single(item => item.Id == Hardware);

        await sut.UpdateSubCategoryAsync(Asha, Hardware, FormOf(hardware), default);

        Assert.Empty(host.Db.AuditEntries);
    }

    [Fact]
    public async Task A_sub_category_that_requests_use_is_deactivated_when_it_is_deleted_and_stays_on_those_requests()
    {
        var (sut, host) = await CreateAsync();
        var requestId = await host.RaiseHardwareAsync();

        var result = await sut.DeleteSubCategoryAsync(Asha, Hardware, default);

        Assert.Equal("Deactivated", result.Outcome);
        Assert.False(result.SubCategory!.IsActive);
        Assert.Equal(1, result.SubCategory.RequestCount);
        var detail = await host.Requests.GetByIdAsync(Ravi, "Requester", requestId, default);
        Assert.Equal("Hardware", detail.SubCategory);
        Assert.Equal(AuditActions.SubCategoryDeactivated, (await host.Db.AuditEntries.SingleAsync()).Action);
    }

    [Fact]
    public async Task A_sub_category_nobody_used_is_removed_with_its_assignee_links()
    {
        var (sut, host) = await CreateAsync();
        var created = await sut.CreateSubCategoryAsync(Asha, Form(), default);
        host.Db.AssigneeSubCategories.Add(new AssigneeSubCategory { AssigneeId = Sam, SubCategoryId = created.Id, CreatedAt = host.Clock.GetUtcNow() });
        await host.Db.SaveChangesAsync();

        var result = await sut.DeleteSubCategoryAsync(Asha, created.Id, default);

        Assert.Equal("Deleted", result.Outcome);
        Assert.Null(result.SubCategory);
        Assert.False(await host.Db.SubCategories.AnyAsync(item => item.Id == created.Id));
        Assert.Empty(host.Db.AssigneeSubCategories);
        Assert.Contains(host.Db.AuditEntries, entry => entry.Action == AuditActions.SubCategoryDeleted && entry.SubjectId == created.Id);
    }

    [Fact]
    public async Task Deleting_an_unknown_sub_category_is_not_found()
    {
        var (sut, _) = await CreateAsync();

        await Assert.ThrowsAsync<NotFoundException>(() => sut.DeleteSubCategoryAsync(Asha, 999, default));
    }

    [Fact]
    public async Task A_deactivated_sub_category_cannot_be_picked_for_a_new_request_until_it_is_activated_again()
    {
        var (sut, host) = await CreateAsync();
        var hardware = (await sut.ListSubCategoriesAsync(default)).Single(item => item.Id == Hardware);
        await sut.UpdateSubCategoryAsync(Asha, Hardware, FormOf(hardware) with { IsActive = false }, default);

        await Assert.ThrowsAsync<NotFoundException>(() => host.RaiseHardwareAsync());

        await sut.UpdateSubCategoryAsync(Asha, Hardware, FormOf(hardware) with { IsActive = true }, default);
        Assert.True(await host.RaiseHardwareAsync() > 0);
        Assert.Equal(
            new[] { AuditActions.SubCategoryDeactivated, AuditActions.SubCategoryReactivated },
            host.Db.AuditEntries.OrderBy(entry => entry.Id).Select(entry => entry.Action).ToArray());
    }

    [Fact]
    public async Task A_sub_category_cannot_be_activated_while_the_category_is_inactive()
    {
        var (sut, host) = await CreateAsync();
        foreach (var item in await host.Db.SubCategories.ToListAsync())
        {
            item.IsActive = false;
        }

        (await host.Db.Categories.SingleAsync()).IsActive = false;
        await host.Db.SaveChangesAsync();
        var hardware = (await sut.ListSubCategoriesAsync(default)).Single(item => item.Id == Hardware);

        var failure = await Assert.ThrowsAsync<ConflictException>(() => sut.UpdateSubCategoryAsync(Asha, Hardware, FormOf(hardware) with { IsActive = true }, default));
        await Assert.ThrowsAsync<ConflictException>(() => sut.CreateSubCategoryAsync(Asha, Form(), default));

        Assert.Equal("isActive", failure.Field);
        Assert.Contains("Activate the category", failure.Message);
    }

    [Fact]
    public async Task The_category_name_and_description_can_be_edited_and_are_shown_to_requesters()
    {
        var (sut, host) = await CreateAsync();
        var catalog = new CatalogService(host.Db, Mock.Of<ISettingsService>());

        var saved = await sut.UpdateCategoryAsync(Asha, new UpdateCategoryDto("  IT Services ", "Everything IT.", true), default);
        var seenByRequesters = await catalog.GetCategoryAsync(default);

        Assert.Equal("IT Services", saved.Name);
        Assert.Equal(9, saved.ActiveSubCategoryCount);
        Assert.Equal("IT Services", seenByRequesters.Name);
        Assert.Equal("Everything IT.", seenByRequesters.Description);
        var entry = await host.Db.AuditEntries.SingleAsync();
        Assert.Equal(AuditActions.CategoryUpdated, entry.Action);
        Assert.Equal(AuditActions.CategorySubject, entry.SubjectType);
        Assert.Contains("name IT Support to IT Services", entry.Detail);
    }

    [Fact]
    public async Task The_category_cannot_be_deactivated_while_it_has_active_sub_categories()
    {
        var (sut, host) = await CreateAsync();
        var category = await sut.GetCategoryAsync(default);

        var failure = await Assert.ThrowsAsync<ConflictException>(
            () => sut.UpdateCategoryAsync(Asha, new UpdateCategoryDto(category.Name, category.Description, false), default));

        Assert.Equal("isActive", failure.Field);
        Assert.Contains("still has 9 active sub-categories", failure.Message);
        Assert.True((await host.Db.Categories.SingleAsync()).IsActive);
        Assert.Empty(host.Db.AuditEntries);
    }

    [Fact]
    public async Task The_category_can_be_deactivated_once_every_sub_category_is_inactive_and_activated_again()
    {
        var (sut, host) = await CreateAsync();
        foreach (var item in await host.Db.SubCategories.ToListAsync())
        {
            item.IsActive = false;
        }

        await host.Db.SaveChangesAsync();
        var category = await sut.GetCategoryAsync(default);

        var off = await sut.UpdateCategoryAsync(Asha, new UpdateCategoryDto(category.Name, category.Description, false), default);
        var on = await sut.UpdateCategoryAsync(Asha, new UpdateCategoryDto(category.Name, category.Description, true), default);

        Assert.False(off.IsActive);
        Assert.True(on.IsActive);
        Assert.Equal(
            new[] { AuditActions.CategoryDeactivated, AuditActions.CategoryReactivated },
            host.Db.AuditEntries.OrderBy(entry => entry.Id).Select(entry => entry.Action).ToArray());
    }

    [Fact]
    public async Task The_audit_log_lists_catalogue_changes_newest_first_and_leaves_account_entries_out()
    {
        var (sut, host) = await CreateAsync();
        host.Db.AuditEntries.Add(new AuditEntry { ActorId = Asha, Action = AuditActions.UserCreated, TargetUserId = Ravi, CreatedAt = host.Clock.GetUtcNow() });
        await host.Db.SaveChangesAsync();
        await sut.CreateSubCategoryAsync(Asha, Form("First"), default);
        host.Clock.Advance(TimeSpan.FromMinutes(5));
        await sut.CreateSubCategoryAsync(Asha, Form("Second"), default);

        var audit = await sut.GetAuditAsync(default);

        Assert.Equal(2, audit.Count);
        Assert.Contains("Second", audit[0].Detail);
        Assert.Contains("First", audit[1].Detail);
        Assert.All(audit, entry => Assert.Equal("Asha Admin", entry.ActorName));
    }
}
