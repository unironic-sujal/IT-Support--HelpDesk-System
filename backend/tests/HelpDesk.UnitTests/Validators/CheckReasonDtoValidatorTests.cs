using FluentValidation.TestHelper;
using HelpDesk.Api.Data;
using HelpDesk.Api.Dtos;
using HelpDesk.Api.Validators;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace HelpDesk.UnitTests.Validators;

public class CheckReasonDtoValidatorTests
{
    private const int Hardware = 1;
    private const int Vpn = 7;

    private static async Task<TestValidationResult<CheckReasonDto>> ValidateAsync(string reason, int subCategoryId)
    {
        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        await db.Database.EnsureCreatedAsync();
        return await new CheckReasonDtoValidator(db).TestValidateAsync(new CheckReasonDto(reason, subCategoryId));
    }

    [Fact]
    public async Task A_reason_for_the_vpn_sub_category_passes() =>
        (await ValidateAsync("Client project on site.", Vpn)).ShouldNotHaveAnyValidationErrors();

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task The_reason_is_required(string reason) =>
        (await ValidateAsync(reason, Vpn)).ShouldHaveValidationErrorFor(dto => dto.Reason);

    [Fact]
    public async Task The_reason_is_limited_to_500_characters()
    {
        (await ValidateAsync(new string('a', 500), Vpn)).ShouldNotHaveValidationErrorFor(dto => dto.Reason);
        (await ValidateAsync(new string('a', 501), Vpn)).ShouldHaveValidationErrorFor(dto => dto.Reason);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(999)]
    [InlineData(Hardware)]
    public async Task Only_the_vpn_sub_category_may_be_checked(int subCategoryId) =>
        (await ValidateAsync("Client project on site.", subCategoryId)).ShouldHaveValidationErrorFor(dto => dto.SubCategoryId);
}
