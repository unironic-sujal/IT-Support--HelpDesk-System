using HelpDesk.Api.Data;
using HelpDesk.Api.Domain.Enums;
using HelpDesk.Api.Dtos;
using HelpDesk.Api.Validators;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;
using Xunit;

namespace HelpDesk.UnitTests.Validators;

public class CreateRequestDtoValidatorTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 1, 9, 0, 0, TimeSpan.Zero);

    private static async Task<CreateRequestDtoValidator> CreateSutAsync()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        var db = new AppDbContext(options);
        await db.Database.EnsureCreatedAsync();
        return new CreateRequestDtoValidator(db, new FakeTimeProvider(Now));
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

    private static CreateRequestDto Vpn(decimal? months = 3, DateOnly? start = null, string? reason = "VPN access for a client project") =>
        new("VPN access for a client project", "I need to work from the client site.", 7, null, null, null, months, start ?? new DateOnly(2026, 12, 1), reason);

    [Fact]
    public async Task The_example_of_three_months_from_the_first_of_december_is_accepted()
    {
        var sut = await CreateSutAsync();

        var result = await sut.ValidateAsync(Vpn());

        Assert.True(result.IsValid);
    }

    [Fact]
    public async Task A_start_date_today_is_accepted_and_yesterday_is_not()
    {
        var sut = await CreateSutAsync();

        Assert.True((await sut.ValidateAsync(Vpn(start: new DateOnly(2026, 12, 1)))).IsValid);
        var yesterday = await sut.ValidateAsync(Vpn(start: new DateOnly(2026, 11, 30)));

        Assert.Contains(yesterday.Errors, e => e.PropertyName == "VpnStartDate" && e.ErrorMessage.Contains("past"));
    }

    [Theory]
    [InlineData(4)]
    [InlineData(6)]
    [InlineData(12)]
    public async Task More_than_three_months_is_refused_and_the_message_names_the_policy(int months)
    {
        var sut = await CreateSutAsync();

        var result = await sut.ValidateAsync(Vpn(months));

        Assert.Contains(result.Errors, e => e.PropertyName == "VpnDurationMonths" && e.ErrorMessage.Contains("3 months") && e.ErrorMessage.Contains("security policy"));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(1.5)]
    [InlineData(2.9)]
    public async Task Zero_negative_and_fractional_durations_are_refused(double months)
    {
        var sut = await CreateSutAsync();

        var result = await sut.ValidateAsync(Vpn((decimal)months));

        Assert.Contains(result.Errors, e => e.PropertyName == "VpnDurationMonths");
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public async Task One_to_three_whole_months_are_accepted(int months)
    {
        var sut = await CreateSutAsync();

        Assert.True((await sut.ValidateAsync(Vpn(months))).IsValid);
    }

    [Fact]
    public async Task Every_vpn_field_is_required()
    {
        var sut = await CreateSutAsync();

        var result = await sut.ValidateAsync(new CreateRequestDto("VPN access please", "I need to work remotely.", 7, null, null, null));

        Assert.Contains(result.Errors, e => e.PropertyName == "VpnStartDate");
        Assert.Contains(result.Errors, e => e.PropertyName == "VpnDurationMonths");
        Assert.Contains(result.Errors, e => e.PropertyName == "VpnReason");
    }

    [Theory]
    [InlineData("too short")]
    [InlineData("         ")]
    public async Task The_reason_must_be_at_least_ten_characters(string reason)
    {
        var sut = await CreateSutAsync();

        var result = await sut.ValidateAsync(Vpn(reason: reason));

        Assert.Contains(result.Errors, e => e.PropertyName == "VpnReason");
    }

    [Fact]
    public async Task The_reason_is_limited_to_five_hundred_characters()
    {
        var sut = await CreateSutAsync();

        Assert.True((await sut.ValidateAsync(Vpn(reason: new string('a', 500)))).IsValid);
        Assert.Contains((await sut.ValidateAsync(Vpn(reason: new string('a', 501)))).Errors, e => e.PropertyName == "VpnReason");
    }

    [Fact]
    public async Task Vpn_fields_are_ignored_for_other_sub_categories()
    {
        var sut = await CreateSutAsync();

        var result = await sut.ValidateAsync(new CreateRequestDto("Laptop will not boot", "It shows a black screen.", 1, "LT-0042", DeviceType.Laptop, null, 99, new DateOnly(2001, 1, 1), "x"));

        Assert.True(result.IsValid);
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
