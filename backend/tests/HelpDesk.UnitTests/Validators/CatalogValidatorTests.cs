using FluentValidation.TestHelper;
using HelpDesk.Api.Domain.Enums;
using HelpDesk.Api.Dtos;
using HelpDesk.Api.Validators;
using Xunit;

namespace HelpDesk.UnitTests.Validators;

public class CatalogValidatorTests
{
    private readonly SaveSubCategoryDtoValidator _sut = new();

    private static SaveSubCategoryDto Valid(
        string name = "Software Licences",
        string description = "Licence keys and seat changes.",
        Priority defaultPriority = Priority.Medium,
        Priority minimumPriority = Priority.Low,
        bool isOutage = false) =>
        new(name, description, defaultPriority, minimumPriority, false, FieldRule.Optional, FieldRule.Hidden, false, false, isOutage);

    [Fact]
    public void A_complete_sub_category_passes() => _sut.TestValidate(Valid()).ShouldNotHaveAnyValidationErrors();

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void A_name_is_required(string name) =>
        _sut.TestValidate(Valid(name: name)).ShouldHaveValidationErrorFor(dto => dto.Name).WithErrorMessage("Name is required.");

    [Fact]
    public void A_name_of_one_character_is_too_short() =>
        _sut.TestValidate(Valid(name: " A ")).ShouldHaveValidationErrorFor(dto => dto.Name).WithErrorMessage("Name must be at least 2 characters.");

    [Fact]
    public void A_name_of_101_characters_is_too_long() =>
        _sut.TestValidate(Valid(name: new string('a', 101))).ShouldHaveValidationErrorFor(dto => dto.Name);

    [Fact]
    public void A_description_is_required() =>
        _sut.TestValidate(Valid(description: " ")).ShouldHaveValidationErrorFor(dto => dto.Description).WithErrorMessage("Description is required.");

    [Fact]
    public void A_description_of_501_characters_is_too_long() =>
        _sut.TestValidate(Valid(description: new string('a', 501))).ShouldHaveValidationErrorFor(dto => dto.Description);

    [Fact]
    public void A_description_of_500_characters_is_fine() =>
        _sut.TestValidate(Valid(description: new string('a', 500))).ShouldNotHaveValidationErrorFor(dto => dto.Description);

    [Fact]
    public void Critical_is_never_a_default() =>
        _sut.TestValidate(Valid(defaultPriority: Priority.Critical, minimumPriority: Priority.Critical))
            .ShouldHaveValidationErrorFor(dto => dto.DefaultPriority)
            .WithErrorMessage("Critical is never a default priority. Choose High, Medium or Low.");

    [Fact]
    public void Critical_is_not_a_minimum_either() =>
        _sut.TestValidate(Valid(minimumPriority: Priority.Critical))
            .ShouldHaveValidationErrorFor(dto => dto.MinimumPriority);

    [Fact]
    public void A_default_lower_than_the_minimum_is_refused_with_a_clear_message() =>
        _sut.TestValidate(Valid(defaultPriority: Priority.Low, minimumPriority: Priority.High))
            .ShouldHaveValidationErrorFor(dto => dto.DefaultPriority)
            .WithErrorMessage("The default priority (Low) is lower than the minimum priority (High). Raise the default or lower the minimum.");

    [Theory]
    [InlineData(Priority.High, Priority.High)]
    [InlineData(Priority.High, Priority.Low)]
    [InlineData(Priority.Medium, Priority.Medium)]
    [InlineData(Priority.Low, Priority.Low)]
    public void A_default_at_least_as_urgent_as_the_minimum_passes(Priority defaultPriority, Priority minimumPriority) =>
        _sut.TestValidate(Valid(defaultPriority: defaultPriority, minimumPriority: minimumPriority)).ShouldNotHaveAnyValidationErrors();

    [Fact]
    public void An_unknown_priority_is_refused() =>
        _sut.TestValidate(Valid(defaultPriority: (Priority)9)).ShouldHaveValidationErrorFor(dto => dto.DefaultPriority);

    [Fact]
    public void An_outage_must_have_a_minimum_of_high() =>
        _sut.TestValidate(Valid(defaultPriority: Priority.High, minimumPriority: Priority.Low, isOutage: true))
            .ShouldHaveValidationErrorFor(dto => dto.MinimumPriority)
            .WithErrorMessage("An outage sub-category has a minimum priority of High.");

    [Fact]
    public void An_outage_must_have_a_default_of_high() =>
        _sut.TestValidate(Valid(defaultPriority: Priority.Medium, minimumPriority: Priority.High, isOutage: true))
            .ShouldHaveValidationErrorFor(dto => dto.DefaultPriority)
            .WithErrorMessage("An outage sub-category has a default priority of High.");

    [Fact]
    public void An_outage_at_high_and_high_passes() =>
        _sut.TestValidate(Valid(defaultPriority: Priority.High, minimumPriority: Priority.High, isOutage: true)).ShouldNotHaveAnyValidationErrors();

    [Fact]
    public void An_unknown_field_rule_is_refused() =>
        _sut.TestValidate(Valid() with { AssetTagRule = (FieldRule)7 }).ShouldHaveValidationErrorFor(dto => dto.AssetTagRule);

    [Fact]
    public void The_category_needs_a_name_and_a_description()
    {
        var sut = new UpdateCategoryDtoValidator();

        var result = sut.TestValidate(new UpdateCategoryDto(" ", " ", true));

        result.ShouldHaveValidationErrorFor(dto => dto.Name).WithErrorMessage("Name is required.");
        result.ShouldHaveValidationErrorFor(dto => dto.Description).WithErrorMessage("Description is required.");
    }

    [Fact]
    public void A_category_with_limits_respected_passes() =>
        new UpdateCategoryDtoValidator().TestValidate(new UpdateCategoryDto(new string('a', 100), new string('b', 500), true)).ShouldNotHaveAnyValidationErrors();

    [Fact]
    public void A_category_name_of_101_characters_is_too_long() =>
        new UpdateCategoryDtoValidator().TestValidate(new UpdateCategoryDto(new string('a', 101), "ok", true)).ShouldHaveValidationErrorFor(dto => dto.Name);
}
