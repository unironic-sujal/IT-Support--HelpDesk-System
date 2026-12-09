using HelpDesk.Api.Data;
using HelpDesk.Api.Domain.Enums;
using HelpDesk.Api.Dtos;
using HelpDesk.Api.Validators;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace HelpDesk.UnitTests.Validators;

public class CreateRequestDtoValidatorTests
{
    private static async Task<CreateRequestDtoValidator> CreateSutAsync()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        var db = new AppDbContext(options);
        await db.Database.EnsureCreatedAsync();
        return new CreateRequestDtoValidator(db);
    }

    private static CreateRequestDto Dto(
        int subCategoryId,
        string? assetTag = null,
        DeviceType? deviceType = null,
        string? targetSystem = null,
        string title = "Laptop will not boot") =>
        new(title, "It shows a black screen after the update.", subCategoryId, assetTag, deviceType, targetSystem);

    [Fact]
    public async Task A_valid_hardware_request_passes()
    {
        var sut = await CreateSutAsync();

        var result = await sut.ValidateAsync(Dto(1, "LT-0042", DeviceType.Laptop));

        Assert.True(result.IsValid);
    }

    [Fact]
    public async Task Hardware_without_asset_tag_and_device_type_is_rejected()
    {
        var sut = await CreateSutAsync();

        var result = await sut.ValidateAsync(Dto(1));

        Assert.Contains(result.Errors, e => e.PropertyName == "AssetTag");
        Assert.Contains(result.Errors, e => e.PropertyName == "DeviceType");
    }

    [Theory]
    [InlineData("ab")]
    [InlineData("has space")]
    [InlineData("bad_tag!")]
    [InlineData("this-asset-tag-is-far-too-long")]
    public async Task A_badly_formatted_asset_tag_is_rejected(string assetTag)
    {
        var sut = await CreateSutAsync();

        var result = await sut.ValidateAsync(Dto(1, assetTag, DeviceType.Laptop));

        Assert.Contains(result.Errors, e => e.PropertyName == "AssetTag");
    }

    [Fact]
    public async Task Optional_fields_may_be_empty_but_are_checked_when_given()
    {
        var sut = await CreateSutAsync();

        Assert.True((await sut.ValidateAsync(Dto(2))).IsValid);
        Assert.False((await sut.ValidateAsync(Dto(2, "bad tag"))).IsValid);
    }

    [Fact]
    public async Task Account_and_Access_requires_a_target_system()
    {
        var sut = await CreateSutAsync();

        var missing = await sut.ValidateAsync(Dto(5));
        var given = await sut.ValidateAsync(Dto(5, targetSystem: "Shared finance folder"));

        Assert.Contains(missing.Errors, e => e.PropertyName == "TargetSystem");
        Assert.True(given.IsValid);
    }

    [Fact]
    public async Task The_outage_sub_category_needs_no_extra_fields()
    {
        var sut = await CreateSutAsync();

        Assert.True((await sut.ValidateAsync(Dto(4))).IsValid);
    }

    [Fact]
    public async Task Vpn_access_is_refused_for_now()
    {
        var sut = await CreateSutAsync();

        var result = await sut.ValidateAsync(Dto(7));

        Assert.Contains(result.Errors, e => e.PropertyName == "SubCategoryId" && e.ErrorMessage.Contains("not available"));
    }

    [Fact]
    public async Task An_unknown_sub_category_is_rejected()
    {
        var sut = await CreateSutAsync();

        var result = await sut.ValidateAsync(Dto(999));

        Assert.Contains(result.Errors, e => e.PropertyName == "SubCategoryId");
    }

    [Fact]
    public async Task A_short_title_is_rejected()
    {
        var sut = await CreateSutAsync();

        var result = await sut.ValidateAsync(Dto(4, title: "abc"));

        Assert.Contains(result.Errors, e => e.PropertyName == "Title");
    }
}
