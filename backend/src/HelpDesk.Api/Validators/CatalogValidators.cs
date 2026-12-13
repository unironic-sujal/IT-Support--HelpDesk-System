using FluentValidation;
using HelpDesk.Api.Domain.Enums;
using HelpDesk.Api.Dtos;

namespace HelpDesk.Api.Validators;

public sealed class SaveSubCategoryDtoValidator : AbstractValidator<SaveSubCategoryDto>
{
    public SaveSubCategoryDtoValidator()
    {
        RuleFor(dto => dto.Name)
            .Cascade(CascadeMode.Stop)
            .NotEmpty().WithMessage("Name is required.")
            .Must(name => name.Trim().Length >= 2).WithMessage("Name must be at least 2 characters.")
            .MaximumLength(100).WithMessage("Name can be at most 100 characters.");

        RuleFor(dto => dto.Description)
            .Cascade(CascadeMode.Stop)
            .NotEmpty().WithMessage("Description is required.")
            .MaximumLength(500).WithMessage("Description can be at most 500 characters.");

        RuleFor(dto => dto.DefaultPriority)
            .Cascade(CascadeMode.Stop)
            .IsInEnum().WithMessage("Default priority must be High, Medium or Low.")
            .NotEqual(Priority.Critical).WithMessage("Critical is never a default priority. Choose High, Medium or Low.");

        RuleFor(dto => dto.MinimumPriority)
            .Cascade(CascadeMode.Stop)
            .IsInEnum().WithMessage("Minimum priority must be High, Medium or Low.")
            .NotEqual(Priority.Critical).WithMessage("The minimum priority cannot be Critical, because Critical is never a default. Choose High, Medium or Low.");

        // A smaller number is more urgent. The default may not be less urgent than the minimum (US-3.2 AC5).
        RuleFor(dto => dto.DefaultPriority)
            .Must((dto, defaultPriority) => defaultPriority <= dto.MinimumPriority)
            .WithMessage(dto => $"The default priority ({dto.DefaultPriority}) is lower than the minimum priority ({dto.MinimumPriority}). Raise the default or lower the minimum.")
            .When(dto => Enum.IsDefined(dto.DefaultPriority) && Enum.IsDefined(dto.MinimumPriority)
                && dto.DefaultPriority != Priority.Critical && dto.MinimumPriority != Priority.Critical);

        // An outage is always at least High and can never be lowered (section 3 of the stories).
        RuleFor(dto => dto.MinimumPriority)
            .Equal(Priority.High).WithMessage("An outage sub-category has a minimum priority of High.")
            .When(dto => dto.IsOutage && Enum.IsDefined(dto.MinimumPriority) && dto.MinimumPriority != Priority.Critical);
        RuleFor(dto => dto.DefaultPriority)
            .Equal(Priority.High).WithMessage("An outage sub-category has a default priority of High.")
            .When(dto => dto.IsOutage && Enum.IsDefined(dto.DefaultPriority) && dto.DefaultPriority != Priority.Critical);

        RuleFor(dto => dto.AssetTagRule).IsInEnum().WithMessage("Choose hidden, optional or required for the asset tag.");
        RuleFor(dto => dto.DeviceTypeRule).IsInEnum().WithMessage("Choose hidden, optional or required for the device type.");
    }
}

public sealed class UpdateCategoryDtoValidator : AbstractValidator<UpdateCategoryDto>
{
    public UpdateCategoryDtoValidator()
    {
        RuleFor(dto => dto.Name)
            .Cascade(CascadeMode.Stop)
            .NotEmpty().WithMessage("Name is required.")
            .Must(name => name.Trim().Length >= 2).WithMessage("Name must be at least 2 characters.")
            .MaximumLength(100).WithMessage("Name can be at most 100 characters.");

        RuleFor(dto => dto.Description)
            .Cascade(CascadeMode.Stop)
            .NotEmpty().WithMessage("Description is required.")
            .MaximumLength(500).WithMessage("Description can be at most 500 characters.");
    }
}
